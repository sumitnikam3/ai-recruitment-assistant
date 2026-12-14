using System.Collections.Concurrent;
using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Data;

/// <summary>
/// Used when no MongoDB connection string is configured (local runs and tests).
/// Data is lost when the app restarts.
/// </summary>
public sealed class InMemoryStore : IJobStore, ICandidateStore
{
    private readonly ConcurrentDictionary<string, Job> _jobs = new();
    private readonly ConcurrentDictionary<string, Candidate> _candidates = new();

    Task<List<Job>> IJobStore.GetSamplesAsync(CancellationToken ct) =>
        Task.FromResult(_jobs.Values.Where(j => j.IsSample).OrderBy(j => j.CreatedAt).ToList());

    Task<Job?> IJobStore.GetAsync(string id, CancellationToken ct) =>
        Task.FromResult(_jobs.TryGetValue(id, out var j) ? j : null);

    Task IJobStore.InsertAsync(Job job, CancellationToken ct)
    {
        _jobs[job.Id] = job;
        return Task.CompletedTask;
    }

    Task IJobStore.SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct)
    {
        if (_jobs.TryGetValue(id, out var j)) j.Embedding = embedding;
        return Task.CompletedTask;
    }

    public Task<List<Candidate>> GetByJobAsync(string jobId, CancellationToken ct) =>
        Task.FromResult(_candidates.Values.Where(c => c.JobId == jobId).OrderBy(c => c.CreatedAt).ToList());

    Task<Candidate?> ICandidateStore.GetAsync(string jobId, string id, CancellationToken ct) =>
        Task.FromResult(_candidates.TryGetValue(id, out var c) && c.JobId == jobId ? c : null);

    public Task<int> CountByJobAsync(string jobId, CancellationToken ct) =>
        Task.FromResult(_candidates.Values.Count(c => c.JobId == jobId));

    Task ICandidateStore.InsertAsync(Candidate candidate, CancellationToken ct)
    {
        _candidates[candidate.Id] = candidate;
        return Task.CompletedTask;
    }

    Task ICandidateStore.SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct)
    {
        if (_candidates.TryGetValue(id, out var c)) c.Embedding = embedding;
        return Task.CompletedTask;
    }

    public Task SetAnalysisAsync(string id, string name, MatchAnalysis analysis, CancellationToken ct)
    {
        if (_candidates.TryGetValue(id, out var c))
        {
            c.Name = name;
            c.Analysis = analysis;
        }
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(string jobId, string id, CancellationToken ct) =>
        Task.FromResult(_candidates.TryGetValue(id, out var c) && c.JobId == jobId && _candidates.TryRemove(id, out _));

    public Task<List<ScoredCandidate>> SearchAsync(string jobId, float[] query, int limit, CancellationToken ct) =>
        Task.FromResult(_candidates.Values
            .Where(c => c.JobId == jobId && c.Embedding is not null)
            .Select(c => new ScoredCandidate(c, VectorMath.Cosine(query, c.Embedding!)))
            .OrderByDescending(s => s.Similarity)
            .Take(limit)
            .ToList());
}
