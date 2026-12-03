namespace GDF.SceneLoader
{
    /// <summary>
    /// Represents the result of an Addressables-backed scene operation with an optional failure description.
    /// </summary>
    public readonly struct LoadResult
    {
        /// <summary>
        /// Gets whether the scene operation completed successfully.
        /// </summary>
        public bool Success { get; }

        /// <summary>
        /// Gets the failure description when <see cref="Success"/> is <see langword="false"/>.
        /// </summary>
        public string Error { get; }

        /// <summary>
        /// Gets whether the caller canceled the operation through its cancellation token; <see cref="Success"/> is then
        /// <see langword="false"/> and <see cref="Error"/> says so.
        /// </summary>
        public bool Canceled { get; }

        private LoadResult(bool success, string error = null, bool canceled = false)
        {
            Success = success;
            Error = error;
            Canceled = canceled;
        }

        internal static LoadResult CreateSuccess() => new(true);

        internal static LoadResult CreateError(string error) => new(false, error);

        internal static LoadResult CreateCanceled() => new(false, Internal.SceneLoaderMessages.LOAD_CANCELED, true);
    }
}
