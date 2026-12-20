namespace DKNet.StaticData.App.Tests.Files.Support;

/// <summary>
/// Spec DRK-2686 §5 "A file stored before the content check keeps working": a stored file whose extension the upload
/// no longer accepts, made without the upload route refusing it.
/// </summary>
internal static class LegacyFiles
{
    /// <summary>
    /// "Given owner &lt;owner&gt; has the file &lt;fileName&gt; of &lt;size&gt; bytes, stored before the content check" for a
    /// <c>.txt</c> name: uploads <paramref name="size"/> bytes as a <c>.pdf</c>, then rewrites the stored details to
    /// <paramref name="fileName"/> with <c>text/plain</c> and moves the bytes to the <c>.txt</c> storage key, as an
    /// upload made before the change stored them. Returns the file id.
    /// </summary>
    public static async Task<Guid> HasTextFileStoredBeforeTheContentCheckAsync(FilesApi api, string owner, string fileName, int size)
    {
        var fileId = await api.HasFileAsync(owner, Path.ChangeExtension(fileName, ".pdf"), Bytes.Of(size));
        await StoredFileRows.SetStoredAsAsync(api, fileId, fileName, "text/plain", $"files/{fileId}.txt");
        File.Move(
            Path.Combine(api.Host.BlobRoot, "files", $"{fileId}.pdf"),
            Path.Combine(api.Host.BlobRoot, "files", $"{fileId}.txt"));
        api.StoredBlobs().ShouldBe([$"files/{fileId}.txt"]);
        return fileId;
    }
}
