namespace OutWit.Shared.Intelligence.Providers.Interfaces
{
    /// <summary>
    /// Where a host keeps the images of its conversations, apart from their messages: a message then holds a key, and
    /// not the bytes.
    /// </summary>
    public interface IIntelligenceAttachments
    {
        /// <summary>
        /// Keeps an image.
        /// </summary>
        /// <param name="mediaType">Its media type (<c>image/png</c>).</param>
        /// <param name="data">Its bytes.</param>
        /// <returns>The key it is asked for by; the same bytes may be given the same key.</returns>
        string Keep(string mediaType, byte[] data);

        /// <summary>
        /// The bytes of a kept image.
        /// </summary>
        /// <param name="key">The key it was kept under.</param>
        /// <returns>The bytes; null when they are no longer there, and the image is then an unread part.</returns>
        byte[]? Find(string key);
    }
}
