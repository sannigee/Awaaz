namespace Awaaz.Core;

/// <summary>A model made of several files kept together in one folder (translation, Urdu voice).</summary>
public interface IFolderModel
{
    /// <summary>The folder's name under the models folder.</summary>
    string Directory { get; }

    IReadOnlyList<ModelFile> Files { get; }
}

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
        await DownloadFileAsync(model.SourceUrl, DownloadPath(model), model.SizeMb * 1024L * 1024L,
            (done, total) => progress?.Report(Math.Min(1.0, (double)done / total)), cancellationToken);
    }

    /// <summary>The folder of a model made of several files.</summary>
    public string GetDirectory(IFolderModel model) => Path.Combine(modelDirectory, model.Directory);

    public bool IsDownloaded(IFolderModel model) =>
        model.Files.All(f => File.Exists(Path.Combine(GetDirectory(model), f.Name)));

    /// <summary>
    /// Downloads the files of the model that are not there yet, reporting progress from 0 to 1. A stopped
    /// download keeps the finished files, so it continues from there next time.
    /// </summary>
    public async Task DownloadAsync(IFolderModel model, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        string directory = GetDirectory(model);
        Directory.CreateDirectory(directory);
        long total = model.Files.Sum(f => f.Bytes), finished = 0;
        foreach (var file in model.Files)
        {
            string target = Path.Combine(directory, file.Name);
            if (!File.Exists(target))
            {
                long before = finished;
                await DownloadFileAsync(file.Url, target, file.Bytes,
                    (done, _) => progress?.Report(Math.Min(1.0, (double)(before + done) / total)), cancellationToken,
                    expectedBytes: file.Bytes);
            }
            finished += file.Bytes;
        }
        progress?.Report(1.0);
    }

    /// <param name="sizeGuess">Used for progress when the server does not say how big the file is.</param>
    /// <param name="report">Bytes done and bytes in all, after each block.</param>
    /// <param name="expectedBytes">If known, a file of another size is rejected as broken.</param>
    private async Task DownloadFileAsync(string url, string target, long sizeGuess, Action<long, long> report,
        CancellationToken cancellationToken, long? expectedBytes = null)
    {
        string temp = target + ".part";
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? sizeGuess;
            long done = 0;

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var file = File.Create(temp))
            {
                var buffer = new byte[1 << 20];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    done += read;
                    report(done, total);
                }
            }

            if (expectedBytes is { } expected && done != expected)
                throw new IOException($"{Path.GetFileName(target)} arrived incomplete ({done} of {expected} bytes). Try again.");
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
