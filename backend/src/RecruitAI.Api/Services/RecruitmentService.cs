using RecruitAI.Api.Data;
using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Services;

public sealed class ValidationException(string message) : Exception(message);
public sealed class NotFoundException(string message) : Exception(message);

public sealed record RankResult(List<RankedCandidateDto> Candidates, string? Notice);

/// <summary>
/// Business logic: creating jobs, adding resumes, AI ranking and Q&amp;A.
/// Ranking = semantic similarity (embeddings + vector search) for every candidate,
/// plus a detailed LLM analysis for the top candidates (cached in the database).
/// </summary>
public sealed class RecruitmentService(IJobStore jobs, ICandidateStore candidates, IAiService ai,
    ILogger<RecruitmentService> logger)
{
    public const int MaxCandidatesPerJob = 15;
    public const int MaxAnalysesPerRank = 8;
    public static readonly TimeSpan VisitorDataLifetime = TimeSpan.FromHours(24);

    public async Task<Job> GetJobAsync(string id, CancellationToken ct) =>
        await jobs.GetAsync(id, ct) ?? throw new NotFoundException("Job not found. Visitor jobs are deleted after 24 hours.");

    public async Task<Job> CreateJobAsync(CreateJobRequest req, CancellationToken ct)
    {
        var title = req.Title?.Trim() ?? "";
        var description = req.Description?.Trim() ?? "";
        if (title.Length is < 2 or > 120) throw new ValidationException("Job title must be 2-120 characters.");
        if (description.Length is < 50 or > 8000) throw new ValidationException("Job description must be 50-8000 characters.");

        var job = new Job
        {
            Title = title,
            Description = description,
            ExpiresAt = DateTime.UtcNow.Add(VisitorDataLifetime)
        };
        await jobs.InsertAsync(job, ct);
        return job;
    }

    public async Task<Candidate> AddCandidateAsync(Job job, string name, string fileName, string resumeText,
        CancellationToken ct)
    {
        if (job.IsSample)
            throw new ValidationException("The sample job is read-only. Create your own job to upload resumes.");
        if (await candidates.CountByJobAsync(job.Id, ct) >= MaxCandidatesPerJob)
            throw new ValidationException($"This demo allows up to {MaxCandidatesPerJob} resumes per job.");

        resumeText = ResumeTextExtractor.Clean(resumeText ?? "");
        if (resumeText.Length is < 50 or > 20_000)
            throw new ValidationException("Resume text must be 50-20,000 characters.");

        var candidate = new Candidate
        {
            JobId = job.Id,
            Name = string.IsNullOrWhiteSpace(name) ? "Candidate" : name.Trim()[..Math.Min(80, name.Trim().Length)],
            FileName = fileName,
            ResumeText = resumeText,
            ExpiresAt = job.ExpiresAt,
            Embedding = await ai.EmbedAsync(resumeText, EmbeddingPurpose.Document, ct)
        };
        await candidates.InsertAsync(candidate, ct);
        return candidate;
    }

    public async Task<RankResult> RankAsync(Job job, CancellationToken ct)
    {
        var all = await candidates.GetByJobAsync(job.Id, ct);
        if (all.Count == 0) return new RankResult([], "Add some resumes first.");

        var jobEmbedding = await EnsureJobEmbeddingAsync(job, ct);
        foreach (var c in all.Where(c => c.Embedding is null))
        {
            c.Embedding = await ai.EmbedAsync(c.ResumeText, EmbeddingPurpose.Document, ct);
            await candidates.SetEmbeddingAsync(c.Id, c.Embedding, ct);
        }

        var scored = await candidates.SearchAsync(job.Id, jobEmbedding, all.Count, ct);

        // Detailed LLM analysis for the most similar candidates that don't have one yet.
        string? notice = null;
        var toAnalyze = scored.Take(MaxAnalysesPerRank).Where(s => s.Candidate.Analysis is null).ToList();
        foreach (var s in toAnalyze)
        {
            try
            {
                var analysis = await ai.AnalyzeMatchAsync(job, s.Candidate.ResumeText, ct);
                var name = string.IsNullOrWhiteSpace(analysis.CandidateName) || analysis.CandidateName == "Unknown candidate"
                    ? s.Candidate.Name
                    : analysis.CandidateName;
                s.Candidate.Analysis = analysis;
                s.Candidate.Name = name;
                await candidates.SetAnalysisAsync(s.Candidate.Id, name, analysis, ct);
            }
            catch (AiUnavailableException ex)
            {
                logger.LogWarning("Stopped analysis early: {Message}", ex.Message);
                notice = "Some candidates are ranked by semantic similarity only because the free AI quota is busy. Click Rank again in a minute.";
                break;
            }
        }

        var ranked = scored
            .OrderByDescending(s => s.Candidate.Analysis?.Score ?? -1)
            .ThenByDescending(s => s.Similarity)
            .Select((s, i) => new RankedCandidateDto(
                i + 1, s.Candidate.Id, s.Candidate.Name, s.Candidate.FileName,
                (int)Math.Round(Math.Clamp(s.Similarity, 0, 1) * 100),
                s.Candidate.Analysis?.Score,
                s.Candidate.Analysis))
            .ToList();

        if (scored.Count > MaxAnalysesPerRank)
            notice ??= $"Detailed AI analysis covers the top {MaxAnalysesPerRank} candidates by similarity.";

        return new RankResult(ranked, notice);
    }

    public async Task<AskResponse> AskAsync(Job job, string question, CancellationToken ct)
    {
        question = question?.Trim() ?? "";
        if (question.Length is < 3 or > 300) throw new ValidationException("Question must be 3-300 characters.");

        var all = await candidates.GetByJobAsync(job.Id, ct);
        if (all.Count == 0) throw new ValidationException("Add some resumes first.");

        foreach (var c in all.Where(c => c.Embedding is null))
        {
            c.Embedding = await ai.EmbedAsync(c.ResumeText, EmbeddingPurpose.Document, ct);
            await candidates.SetEmbeddingAsync(c.Id, c.Embedding, ct);
        }

        // Retrieval-augmented generation: find the most relevant resumes, then let the LLM answer from them.
        var queryEmbedding = await ai.EmbedAsync(question, EmbeddingPurpose.Query, ct);
        var top = (await candidates.SearchAsync(job.Id, queryEmbedding, 4, ct)).Select(s => s.Candidate).ToList();
        var answer = await ai.AnswerAsync(job, question, top, ct);
        return new AskResponse(answer, top.Select(c => c.Name).ToList());
    }

    private async Task<float[]> EnsureJobEmbeddingAsync(Job job, CancellationToken ct)
    {
        if (job.Embedding is not null) return job.Embedding;
        job.Embedding = await ai.EmbedAsync($"{job.Title}\n{job.Description}", EmbeddingPurpose.Query, ct);
        await jobs.SetEmbeddingAsync(job.Id, job.Embedding, ct);
        return job.Embedding;
    }
}
