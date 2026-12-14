using RecruitAI.Api.Data;
using RecruitAI.Api.Domain;
using RecruitAI.Api.Services;

namespace RecruitAI.Api.Endpoints;

public static class JobEndpoints
{
    public const int MaxFilesPerUpload = 5;

    public static void MapJobEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api/jobs");

        // Sample jobs everyone can try.
        api.MapGet("/samples", async (IJobStore jobs, ICandidateStore candidates, CancellationToken ct) =>
        {
            var list = new List<JobDto>();
            foreach (var j in await jobs.GetSamplesAsync(ct))
                list.Add(j.ToDto(await candidates.CountByJobAsync(j.Id, ct)));
            return Results.Ok(list);
        });

        api.MapGet("/{id}", async (string id, RecruitmentService svc, ICandidateStore candidates, CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            return Results.Ok(job.ToDto(await candidates.CountByJobAsync(id, ct)));
        });

        api.MapPost("/", async (CreateJobRequest req, RecruitmentService svc, CancellationToken ct) =>
        {
            var job = await svc.CreateJobAsync(req, ct);
            return Results.Created($"/api/jobs/{job.Id}", job.ToDto(0));
        }).RequireRateLimiting("write");

        api.MapGet("/{id}/candidates", async (string id, RecruitmentService svc, ICandidateStore candidates,
            CancellationToken ct) =>
        {
            await svc.GetJobAsync(id, ct);
            return Results.Ok((await candidates.GetByJobAsync(id, ct)).Select(c => c.ToDto()));
        });

        // Upload PDF/TXT resumes (multipart/form-data, field name "files").
        api.MapPost("/{id}/candidates/upload", async (string id, HttpRequest http, RecruitmentService svc,
            CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            if (!http.HasFormContentType) throw new ValidationException("Please upload files as form data.");

            var form = await http.ReadFormAsync(ct);
            var files = form.Files;
            if (files.Count == 0) throw new ValidationException("Please choose at least one resume.");
            if (files.Count > MaxFilesPerUpload)
                throw new ValidationException($"Upload at most {MaxFilesPerUpload} resumes at a time.");

            var added = new List<CandidateDto>();
            var errors = new List<string>();
            foreach (var file in files)
            {
                try
                {
                    if (file.Length > ResumeTextExtractor.MaxFileBytes)
                        throw new InvalidResumeException($"{file.FileName}: file is larger than 2 MB.");
                    await using var stream = file.OpenReadStream();
                    var text = await ResumeTextExtractor.ExtractAsync(file.FileName, stream, ct);
                    var c = await svc.AddCandidateAsync(job, ResumeTextExtractor.NameFromFile(file.FileName),
                        Path.GetFileName(file.FileName), text, ct);
                    added.Add(c.ToDto());
                }
                catch (InvalidResumeException ex)
                {
                    errors.Add(ex.Message);
                }
            }
            return Results.Ok(new { added, errors });
        }).RequireRateLimiting("write").DisableAntiforgery();

        // Paste resume text instead of uploading a file.
        api.MapPost("/{id}/candidates", async (string id, AddTextCandidateRequest req, RecruitmentService svc,
            CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            var c = await svc.AddCandidateAsync(job, req.Name, "pasted-text", req.ResumeText, ct);
            return Results.Ok(c.ToDto());
        }).RequireRateLimiting("write");

        api.MapDelete("/{id}/candidates/{candidateId}", async (string id, string candidateId,
            RecruitmentService svc, ICandidateStore candidates, CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            if (job.IsSample) throw new ValidationException("The sample job is read-only.");
            return await candidates.DeleteAsync(id, candidateId, ct) ? Results.NoContent() : Results.NotFound();
        });

        api.MapPost("/{id}/rank", async (string id, RecruitmentService svc, CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            return Results.Ok(await svc.RankAsync(job, ct));
        }).RequireRateLimiting("ai");

        api.MapPost("/{id}/ask", async (string id, AskRequest req, RecruitmentService svc, CancellationToken ct) =>
        {
            var job = await svc.GetJobAsync(id, ct);
            return Results.Ok(await svc.AskAsync(job, req.Question, ct));
        }).RequireRateLimiting("ai");
    }
}
