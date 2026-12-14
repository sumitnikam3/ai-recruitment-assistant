using RecruitAI.Api.Data;
using RecruitAI.Api.Domain;
using RecruitAI.Api.Services;

namespace RecruitAI.Api.Tests;

/// <summary>
/// Deterministic stand-in for Gemini: embeddings are bag-of-words hashes,
/// so texts that share words are "similar". The score counts shared keywords.
/// </summary>
public sealed class FakeAiService : IAiService
{
    private const int Dims = 64;
    public int AnalyzeCalls { get; private set; }
    public bool FailAnalysis { get; set; }

    public Task<float[]> EmbedAsync(string text, EmbeddingPurpose purpose, CancellationToken ct)
    {
        var v = new float[Dims];
        foreach (var word in Words(text))
            v[(word.GetHashCode() & 0x7fffffff) % Dims] += 1;
        return Task.FromResult(VectorMath.Normalize(v));
    }

    public Task<MatchAnalysis> AnalyzeMatchAsync(Job job, string resumeText, CancellationToken ct)
    {
        if (FailAnalysis) throw new AiUnavailableException("quota");
        AnalyzeCalls++;
        var shared = Words(job.Description).Intersect(Words(resumeText)).Count();
        var firstLine = resumeText.Split('\n')[0].Split('|')[0].Trim();
        return Task.FromResult(new MatchAnalysis
        {
            CandidateName = firstLine,
            Score = Math.Min(100, shared * 3),
            Summary = $"{shared} shared keywords",
            Strengths = ["s1"],
            Gaps = ["g1"],
            InterviewQuestions = ["q1"]
        });
    }

    public Task<string> AnswerAsync(Job job, string question, IReadOnlyList<Candidate> context, CancellationToken ct) =>
        Task.FromResult($"Answer about {string.Join(", ", context.Select(c => c.Name))}");

    private static HashSet<string> Words(string text) =>
        text.ToLowerInvariant()
            .Split(new[] { ' ', '\n', ',', '.', '(', ')', '-', '/', ':', '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 2)
            .ToHashSet();
}
