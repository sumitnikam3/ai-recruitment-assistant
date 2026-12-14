using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Services;

public interface IAiService
{
    /// <summary>Returns a normalized embedding vector for the text.</summary>
    Task<float[]> EmbedAsync(string text, EmbeddingPurpose purpose, CancellationToken ct);

    /// <summary>Asks the LLM to judge how well one resume fits the job.</summary>
    Task<MatchAnalysis> AnalyzeMatchAsync(Job job, string resumeText, CancellationToken ct);

    /// <summary>Answers a recruiter question using only the given resumes.</summary>
    Task<string> AnswerAsync(Job job, string question, IReadOnlyList<Candidate> context, CancellationToken ct);
}

public enum EmbeddingPurpose { Document, Query }

/// <summary>The AI provider is busy, out of free quota or misconfigured.</summary>
public sealed class AiUnavailableException(string message) : Exception(message);
