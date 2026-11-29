namespace Awaaz.Core;

/// <summary>
/// Keeps downloaded models on disk. Downloading is the only step that needs the internet.
/// Models shipped by the installer sit in <paramref name="bundledDirectory"/> (next to the app) and are
/// used as they are; a downloaded copy in <paramref name="modelDirectory"/> wins if both exist.
/// </summary>
public sealed class ModelStore(string modelDirectory, HttpClient http, string? bundledDirectory = null)
{
    public string GetPath(SpeechModel model)
    {
        string downloaded = DownloadPath(model);
        if (File.Exists(downloaded) || bundledDirectory is null) return downloaded;
        string bundled = Path.Combine(bundledDirectory, model.FileName);
        return File.Exists(bundled) ? bundled : downloaded;
    }

    public bool IsDownloaded(SpeechModel model) => File.Exists(GetPath(model));

    private string DownloadPath(SpeechModel model) => Path.Combine(modelDirectory, model.FileName);

    /// <summary>Downloads the model, reporting progress from 0 to 1. A partial file is never left as the model.</summary>
    public async Task DownloadAsync(SpeechModel model, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (model.SourceUrl is null)
            throw new InvalidOperationException($"{model.DisplayName} is not available for download yet.");

        Directory.CreateDirectory(modelDirectory);
        string target = DownloadPath(model);
        string temp = target + ".part";

        try
        {
            using var response = await http.GetAsync(model.SourceUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? model.SizeMb * 1024L * 1024L;

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var file = File.Create(temp))
            {
                var buffer = new byte[1 << 20];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    done += read;
                    progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }

            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
