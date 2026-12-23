namespace ZolKan.Importer;

internal static class Http
{
    private const long MaxFileBytes = 100 * 1024 * 1024;

    public static async Task DownloadAsync(HttpClient http, Uri url, string path, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                await using var body = await response.Content.ReadAsStreamAsync(ct);
                await using var file = File.Create(path);
                var buffer = new byte[81920];
                int read;
                while ((read = await body.ReadAsync(buffer, ct)) > 0)
                {
                    if (file.Length + read > MaxFileBytes) throw new InvalidDataException("File is larger than 100 MB.");
                    await file.WriteAsync(buffer.AsMemory(0, read), ct);
                }
                return;
            }
            catch (Exception e) when (attempt < 3 && e is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
    }
}
