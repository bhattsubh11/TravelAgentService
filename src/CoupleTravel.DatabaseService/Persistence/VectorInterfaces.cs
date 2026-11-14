namespace CoupleTravel.DatabaseService.Persistence;
// Future pgvector adapters remain private to Database Service; no indexing or generation yet.
public interface IVectorStore
{
    Task UpsertAsync(Guid id, ReadOnlyMemory<float> vector, CancellationToken ct);
}
public interface IEmbeddingRepository
{
    Task<ReadOnlyMemory<float>?> FindAsync(Guid sourceId, CancellationToken ct);
}
public interface ISemanticSearchService
{
    Task<IReadOnlyList<Guid>> SearchAsync(ReadOnlyMemory<float> vector, int limit, CancellationToken ct);
}

