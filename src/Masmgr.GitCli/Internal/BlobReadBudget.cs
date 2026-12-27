using System.IO;

namespace Masmgr.GitCli.Internal
{
    // Each buffered operation owns its budget, including all chunks of a tree query.
    internal sealed class BlobReadBudget(long? maxBlobSizeBytes, long? maxBatchSizeBytes)
    {
        private long _remaining = maxBatchSizeBytes ?? long.MaxValue;

        internal void Reserve(long size)
        {
            if (size < 0)
            {
                throw new InvalidDataException("Invalid blob size.");
            }
            if (size > maxBlobSizeBytes)
            {
                throw new InvalidDataException($"Blob size {size} exceeds MaxBlobSizeBytes ({maxBlobSizeBytes}).");
            }
            if (size > _remaining)
            {
                throw new InvalidDataException($"Batch exceeds MaxBatchSizeBytes ({maxBatchSizeBytes}).");
            }
            _remaining -= size;
        }
    }
}
