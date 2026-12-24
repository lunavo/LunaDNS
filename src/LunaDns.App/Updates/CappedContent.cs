namespace LunaDns.App.Updates;

/// <summary>Reads a response body up to a cap, so a hostile or broken server cannot make the app buffer without limit.</summary>
internal static class CappedContent
{
    public static async Task<byte[]> ReadAsync(HttpResponseMessage response, int cap, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            memory.Write(buffer, 0, read);
            if (memory.Length >= cap) break; // Verify trả TooLarge
        }
        return memory.ToArray();
    }
}
