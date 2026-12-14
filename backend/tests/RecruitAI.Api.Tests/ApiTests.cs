using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RecruitAI.Api.Domain;
using RecruitAI.Api.Services;
using Xunit;

namespace RecruitAI.Api.Tests;

public sealed class ApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WebApplicationFactory<Program> _factory;

    public ApiTests(WebApplicationFactory<Program> factory) => _factory = factory;

    private (HttpClient client, FakeAiService ai) Create()
    {
        var ai = new FakeAiService();
        var client = _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("MONGODB_URI", "");
            b.ConfigureServices(s => s.AddSingleton<IAiService>(ai));
        }).CreateClient();
        return (client, ai);
    }

    private const string Jd = """
        Looking for a .NET Full Stack Developer with C#, ASP.NET Core Web API, Angular,
        SQL Server, microservices and REST experience. Azure or AWS is a plus.
        """;

    private static async Task<JobDto> CreateJob(HttpClient client)
    {
        var res = await client.PostAsJsonAsync("/api/jobs", new CreateJobRequest(".NET Developer", Jd));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JobDto>(Json))!;
    }

    private static MultipartFormDataContent Files(params (string name, string text)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in files)
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "files", name);
        return form;
    }

    [Fact]
    public async Task Health_reports_in_memory_storage()
    {
        var (client, _) = Create();
        var body = await client.GetStringAsync("/health");
        Assert.Contains("in-memory", body);
    }

    [Fact]
    public async Task Sample_job_is_seeded_with_six_candidates_and_is_read_only()
    {
        var (client, _) = Create();
        var samples = await client.GetFromJsonAsync<List<JobDto>>("/api/jobs/samples", Json);
        var sample = Assert.Single(samples!);
        Assert.True(sample.IsSample);
        Assert.Equal(6, sample.CandidateCount);

        var upload = await client.PostAsync($"/api/jobs/{sample.Id}/candidates/upload",
            Files(("cv.txt", new string('x', 100))));
        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
    }

    [Fact]
    public async Task Sample_job_ranking_puts_the_dotnet_angular_developer_first()
    {
        var (client, ai) = Create();
        var sample = (await client.GetFromJsonAsync<List<JobDto>>("/api/jobs/samples", Json))![0];

        var res = await client.PostAsync($"/api/jobs/{sample.Id}/rank", null);
        res.EnsureSuccessStatusCode();
        var result = await res.Content.ReadFromJsonAsync<RankResult>(Json);

        Assert.Equal(6, result!.Candidates.Count);
        Assert.Equal("Ananya Kulkarni", result.Candidates[0].Name);
        Assert.Equal(6, ai.AnalyzeCalls);

        // Second ranking uses the cached analyses.
        await client.PostAsync($"/api/jobs/{sample.Id}/rank", null);
        Assert.Equal(6, ai.AnalyzeCalls);
    }

    [Theory]
    [InlineData("", "A long enough description for a job posting that has more than fifty characters.")]
    [InlineData("Dev", "too short")]
    public async Task Invalid_job_is_rejected(string title, string description)
    {
        var (client, _) = Create();
        var res = await client.PostAsJsonAsync("/api/jobs", new CreateJobRequest(title, description));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("error", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_rank_and_ask_flow_works()
    {
        var (client, _) = Create();
        var job = await CreateJob(client);

        var upload = await client.PostAsync($"/api/jobs/{job.Id}/candidates/upload", Files(
            ("good_dev.txt", "Kiran Rao | .NET developer with C#, ASP.NET Core Web API, Angular, SQL Server, microservices, REST, Azure."),
            ("java_dev.txt", "Neha Singh | Java developer with Spring Boot, Kafka, PostgreSQL and Kubernetes experience for five years."),
            ("photo.png", "not a resume")));
        upload.EnsureSuccessStatusCode();
        var uploadBody = await upload.Content.ReadAsStringAsync();
        Assert.Contains("only PDF and TXT", uploadBody);

        var candidates = await client.GetFromJsonAsync<List<CandidateDto>>($"/api/jobs/{job.Id}/candidates", Json);
        Assert.Equal(2, candidates!.Count);

        var rank = await (await client.PostAsync($"/api/jobs/{job.Id}/rank", null))
            .Content.ReadFromJsonAsync<RankResult>(Json);
        Assert.Equal("Kiran Rao", rank!.Candidates[0].Name);
        Assert.True(rank.Candidates[0].AiScore > rank.Candidates[1].AiScore);
        Assert.True(rank.Candidates[0].SemanticMatch > rank.Candidates[1].SemanticMatch);

        var ask = await client.PostAsJsonAsync($"/api/jobs/{job.Id}/ask", new AskRequest("Who knows Angular?"));
        ask.EnsureSuccessStatusCode();
        var answer = await ask.Content.ReadFromJsonAsync<AskResponse>(Json);
        Assert.Contains("Kiran Rao", answer!.Answer);
    }

    [Fact]
    public async Task Ai_quota_problem_still_returns_similarity_ranking_with_notice()
    {
        var (client, ai) = Create();
        var job = await CreateJob(client);
        await client.PostAsync($"/api/jobs/{job.Id}/candidates/upload",
            Files(("a.txt", "Asha | C# ASP.NET Core Angular SQL Server developer with microservices and REST APIs.")));

        ai.FailAnalysis = true;
        var rank = await (await client.PostAsync($"/api/jobs/{job.Id}/rank", null))
            .Content.ReadFromJsonAsync<RankResult>(Json);

        Assert.Single(rank!.Candidates);
        Assert.Null(rank.Candidates[0].AiScore);
        Assert.NotNull(rank.Notice);
    }

    [Fact]
    public async Task Unknown_job_returns_404()
    {
        var (client, _) = Create();
        var res = await client.GetAsync("/api/jobs/does-not-exist");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Delete_candidate_from_own_job()
    {
        var (client, _) = Create();
        var job = await CreateJob(client);
        var added = await (await client.PostAsJsonAsync($"/api/jobs/{job.Id}/candidates",
                new AddTextCandidateRequest("Test", "Test person with C# and Angular and SQL Server experience for three years.")))
            .Content.ReadFromJsonAsync<CandidateDto>(Json);

        var del = await client.DeleteAsync($"/api/jobs/{job.Id}/candidates/{added!.Id}");
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);
    }

    [Theory]
    [InlineData("priya_sharma-resume.pdf", "Priya Sharma Resume")]
    [InlineData("john.txt", "John")]
    public void Name_is_guessed_from_file_name(string file, string expected) =>
        Assert.Equal(expected, ResumeTextExtractor.NameFromFile(file));
}
