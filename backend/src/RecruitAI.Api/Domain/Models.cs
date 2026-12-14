using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace RecruitAI.Api.Domain;

public sealed class Job
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public float[]? Embedding { get; set; }
    /// <summary>Sample jobs are shared by every visitor and are read-only.</summary>
    public bool IsSample { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Visitor data is deleted automatically (MongoDB TTL index). Null = keep.</summary>
    public DateTime? ExpiresAt { get; set; }
}

public sealed class Candidate
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
    public string JobId { get; set; } = "";
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ResumeText { get; set; } = "";
    public float[]? Embedding { get; set; }
    public MatchAnalysis? Analysis { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
}

/// <summary>Structured result returned by the LLM for one candidate.</summary>
public sealed class MatchAnalysis
{
    public string CandidateName { get; set; } = "";
    public int Score { get; set; }
    public string Summary { get; set; } = "";
    public List<string> Strengths { get; set; } = [];
    public List<string> Gaps { get; set; } = [];
    public List<string> InterviewQuestions { get; set; } = [];
}

public sealed record ScoredCandidate(Candidate Candidate, double Similarity);
