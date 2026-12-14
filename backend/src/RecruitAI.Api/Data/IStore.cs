using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Data;

public interface IJobStore
{
    Task<List<Job>> GetSamplesAsync(CancellationToken ct);
    Task<Job?> GetAsync(string id, CancellationToken ct);
    Task InsertAsync(Job job, CancellationToken ct);
    Task SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct);
}

public interface ICandidateStore
{
    Task<List<Candidate>> GetByJobAsync(string jobId, CancellationToken ct);
    Task<Candidate?> GetAsync(string jobId, string id, CancellationToken ct);
    Task<int> CountByJobAsync(string jobId, CancellationToken ct);
    Task InsertAsync(Candidate candidate, CancellationToken ct);
    Task SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct);
    Task SetAnalysisAsync(string id, string name, MatchAnalysis analysis, CancellationToken ct);
    Task<bool> DeleteAsync(string jobId, string id, CancellationToken ct);

    /// <summary>Semantic search: candidates of one job, most similar to the query vector first.</summary>
    Task<List<ScoredCandidate>> SearchAsync(string jobId, float[] query, int limit, CancellationToken ct);
}

public static class VectorMath
{
    /// <summary>Cosine similarity. Vectors are normalized, but we divide anyway to be safe.</summary>
    public static double Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        return na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    public static float[] Normalize(float[] v)
    {
        var norm = Math.Sqrt(v.Sum(x => (double)x * x));
        return norm == 0 ? v : v.Select(x => (float)(x / norm)).ToArray();
    }
}
