namespace RecruitAI.Api.Domain;

public sealed record CreateJobRequest(string Title, string Description);
public sealed record AddTextCandidateRequest(string Name, string ResumeText);
public sealed record AskRequest(string Question);

public sealed record JobDto(string Id, string Title, string Description, bool IsSample, int CandidateCount, DateTime? ExpiresAt);

public sealed record CandidateDto(
    string Id, string Name, string FileName, string Preview, MatchAnalysis? Analysis);

public sealed record RankedCandidateDto(
    int Rank, string Id, string Name, string FileName,
    int SemanticMatch, int? AiScore, MatchAnalysis? Analysis);

public sealed record AskResponse(string Answer, List<string> Sources);

public static class Mapping
{
    public static JobDto ToDto(this Job j, int count) =>
        new(j.Id, j.Title, j.Description, j.IsSample, count, j.ExpiresAt);

    public static CandidateDto ToDto(this Candidate c) =>
        new(c.Id, c.Name, c.FileName,
            c.ResumeText.Length > 280 ? c.ResumeText[..280] + "…" : c.ResumeText,
            c.Analysis);
}
