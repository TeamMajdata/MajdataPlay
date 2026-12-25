namespace MajdataPlay.Buffers
{
    /// <summary>Test double for the production pool, backed by the shared array pool.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    internal static class Pool<T>
    {
        /// <summary>Rents an array from the shared pool.</summary>
        /// <param name="length">The minimum array length.</param>
        /// <returns>The lease of the array.</returns>
        internal static PooledArray<T> Rent(int length)
        {
            return new PooledArray<T>(length, false);
        }
    }
}
