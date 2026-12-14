using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;
using RecruitAI.Api.Domain;

namespace RecruitAI.Api.Data;

/// <summary>
/// MongoDB Atlas storage. Semantic search uses Atlas Vector Search ($vectorSearch)
/// with a filter on jobId, and falls back to in-process cosine similarity while the
/// vector index is still building.
/// </summary>
public sealed class MongoStore : IJobStore, ICandidateStore
{
    public const string VectorIndexName = "candidate_vector_index";

    private readonly IMongoDatabase _db;
    private readonly IMongoCollection<Job> _jobs;
    private readonly IMongoCollection<Candidate> _candidates;
    private readonly ILogger<MongoStore> _logger;
    private readonly int _dimensions;

    static MongoStore()
    {
        ConventionRegistry.Register("recruitai", new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreExtraElementsConvention(true)
        }, _ => true);
    }

    public MongoStore(IConfiguration config, ILogger<MongoStore> logger)
    {
        _logger = logger;
        _dimensions = config.GetValue("EMBEDDING_DIMENSIONS", 768);
        var client = new MongoClient(config["MONGODB_URI"]);
        _db = client.GetDatabase(config["MONGODB_DATABASE"] ?? "recruitai");
        _jobs = _db.GetCollection<Job>("jobs");
        _candidates = _db.GetCollection<Candidate>("candidates");
    }

    /// <summary>Creates normal indexes, TTL indexes and the Atlas vector index (idempotent).</summary>
    public async Task EnsureIndexesAsync(CancellationToken ct)
    {
        var ttl = new CreateIndexOptions { ExpireAfter = TimeSpan.Zero };
        await _jobs.Indexes.CreateOneAsync(
            new CreateIndexModel<Job>(Builders<Job>.IndexKeys.Ascending(j => j.ExpiresAt), ttl), cancellationToken: ct);
        await _candidates.Indexes.CreateOneAsync(
            new CreateIndexModel<Candidate>(Builders<Candidate>.IndexKeys.Ascending(c => c.ExpiresAt), ttl), cancellationToken: ct);
        await _candidates.Indexes.CreateOneAsync(
            new CreateIndexModel<Candidate>(Builders<Candidate>.IndexKeys.Ascending(c => c.JobId)), cancellationToken: ct);

        var command = new BsonDocument
        {
            { "createSearchIndexes", "candidates" },
            { "indexes", new BsonArray
                {
                    new BsonDocument
                    {
                        { "name", VectorIndexName },
                        { "type", "vectorSearch" },
                        { "definition", new BsonDocument("fields", new BsonArray
                            {
                                new BsonDocument { { "type", "vector" }, { "path", "embedding" },
                                    { "numDimensions", _dimensions }, { "similarity", "cosine" } },
                                new BsonDocument { { "type", "filter" }, { "path", "jobId" } }
                            })
                        }
                    }
                }
            }
        };

        try
        {
            await _db.RunCommandAsync<BsonDocument>(command, cancellationToken: ct);
            _logger.LogInformation("Requested Atlas vector index {Index}.", VectorIndexName);
        }
        catch (MongoCommandException ex) when (ex.Message.Contains("already", StringComparison.OrdinalIgnoreCase)
                                              || ex.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase))
        {
            // Index exists already: nothing to do.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not create the Atlas vector index. In-memory similarity will be used.");
        }
    }

    // ---------- Jobs ----------
    public Task<List<Job>> GetSamplesAsync(CancellationToken ct) =>
        _jobs.Find(j => j.IsSample).SortBy(j => j.CreatedAt).ToListAsync(ct);

    async Task<Job?> IJobStore.GetAsync(string id, CancellationToken ct) =>
        ObjectId.TryParse(id, out _) ? await _jobs.Find(j => j.Id == id).FirstOrDefaultAsync(ct) : null;

    Task IJobStore.InsertAsync(Job job, CancellationToken ct) => _jobs.InsertOneAsync(job, cancellationToken: ct);

    Task IJobStore.SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct) =>
        _jobs.UpdateOneAsync(j => j.Id == id, Builders<Job>.Update.Set(j => j.Embedding, embedding), cancellationToken: ct);

    // ---------- Candidates ----------
    public Task<List<Candidate>> GetByJobAsync(string jobId, CancellationToken ct) =>
        _candidates.Find(c => c.JobId == jobId).SortBy(c => c.CreatedAt).ToListAsync(ct);

    async Task<Candidate?> ICandidateStore.GetAsync(string jobId, string id, CancellationToken ct) =>
        ObjectId.TryParse(id, out _)
            ? await _candidates.Find(c => c.Id == id && c.JobId == jobId).FirstOrDefaultAsync(ct)
            : null;

    public async Task<int> CountByJobAsync(string jobId, CancellationToken ct) =>
        (int)await _candidates.CountDocumentsAsync(c => c.JobId == jobId, cancellationToken: ct);

    Task ICandidateStore.InsertAsync(Candidate candidate, CancellationToken ct) =>
        _candidates.InsertOneAsync(candidate, cancellationToken: ct);

    Task ICandidateStore.SetEmbeddingAsync(string id, float[] embedding, CancellationToken ct) =>
        _candidates.UpdateOneAsync(c => c.Id == id,
            Builders<Candidate>.Update.Set(c => c.Embedding, embedding), cancellationToken: ct);

    public Task SetAnalysisAsync(string id, string name, MatchAnalysis analysis, CancellationToken ct) =>
        _candidates.UpdateOneAsync(c => c.Id == id,
            Builders<Candidate>.Update.Set(c => c.Analysis, analysis).Set(c => c.Name, name), cancellationToken: ct);

    public async Task<bool> DeleteAsync(string jobId, string id, CancellationToken ct) =>
        ObjectId.TryParse(id, out _)
        && (await _candidates.DeleteOneAsync(c => c.Id == id && c.JobId == jobId, ct)).DeletedCount == 1;

    public async Task<List<ScoredCandidate>> SearchAsync(string jobId, float[] query, int limit, CancellationToken ct)
    {
        var withEmbedding = (int)await _candidates.CountDocumentsAsync(
            c => c.JobId == jobId && c.Embedding != null, cancellationToken: ct);
        if (withEmbedding == 0) return [];
        var wanted = Math.Min(limit, withEmbedding);

        try
        {
            PipelineDefinition<Candidate, BsonDocument> pipeline = new[]
            {
                new BsonDocument("$vectorSearch", new BsonDocument
                {
                    { "index", VectorIndexName },
                    { "path", "embedding" },
                    { "queryVector", new BsonArray(query.Select(x => (double)x)) },
                    { "numCandidates", Math.Max(50, limit * 10) },
                    { "limit", limit },
                    { "filter", new BsonDocument("jobId", jobId) }
                }),
                new BsonDocument("$addFields", new BsonDocument("_score",
                    new BsonDocument("$meta", "vectorSearchScore")))
            };

            using var cursor = await _candidates.AggregateAsync(pipeline, cancellationToken: ct);
            var docs = await cursor.ToListAsync(ct);

            // A brand-new index can return partial results while it is still building.
            if (docs.Count >= wanted)
            {
                return docs.Select(d =>
                {
                    var score = d["_score"].ToDouble();
                    var candidate = BsonSerializer.Deserialize<Candidate>(d);
                    // For cosine, Atlas returns (1 + cosine) / 2. Convert back to cosine.
                    return new ScoredCandidate(candidate, 2 * score - 1);
                }).ToList();
            }
            _logger.LogInformation("Vector index returned {Count}/{Wanted} results; using in-memory fallback.",
                docs.Count, wanted);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "$vectorSearch failed; using in-memory fallback.");
        }

        var all = await _candidates.Find(c => c.JobId == jobId && c.Embedding != null).ToListAsync(ct);
        return all.Select(c => new ScoredCandidate(c, VectorMath.Cosine(query, c.Embedding!)))
            .OrderByDescending(s => s.Similarity)
            .Take(limit)
            .ToList();
    }
}
