using System.IO;
using System.Net.Http;
using System.Windows;
using Awaaz.Core;
using Awaaz.Speech;
using Awaaz.Translation;
using Microsoft.Extensions.DependencyInjection;

namespace Awaaz.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        var paths = new AppPaths(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaaz"));

        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
#if DEBUG
        services.AddBlazorWebViewDeveloperTools();
#endif
        services.AddSingleton(paths);
        services.AddSingleton(new ModelStore(
            paths.Models, new HttpClient { Timeout = TimeSpan.FromHours(2) },
            bundledDirectory: Path.Combine(AppContext.BaseDirectory, "models")));
#if DEBUG
        if (Environment.GetEnvironmentVariable("AWAAZ_TEST_AUDIO") is { Length: > 0 } testAudio)
            services.AddSingleton<IAudioRecorder>(new FileAudioRecorder(testAudio));
        else
#endif
            services.AddSingleton<IAudioRecorder, NAudioRecorder>();
        services.AddSingleton<IPlatformActions, WpfPlatformActions>();
        services.AddSingleton<RecognizerFactory>(
            (useGpu, gpuDevice, threads, gpuRuntime) =>
                new WhisperSpeechRecognizer(useGpu, gpuDevice, threads) { LoadGpuRuntime = gpuRuntime });
        services.AddSingleton(WindowsDeviceInfo.Read());
        services.AddSingleton<ISecretStore>(new DpapiSecretStore(Path.Combine(paths.Root, "secrets")));
        services.AddSingleton(sp => new OnlineSpeech(new HttpClient(), sp.GetRequiredService<ISecretStore>()));
        services.AddSingleton<SpeechService>();
        services.AddSingleton<TranslatorFactory>((directory, threads) => new MarianTranslator(directory, threads));
        services.AddSingleton<IOnlineTranslator>(sp => new ChosenOnlineTranslator(
            new GoogleTranslator(new HttpClient()),
            new GeminiTranslator(sp.GetRequiredService<OnlineSpeech>()),
            useGemini: () =>
            {
                var speech = sp.GetRequiredService<SpeechService>();
                return speech.Settings.TranslateWithGemini && speech.Online.HasKey;
            }));
        services.AddSingleton<TranslationService>();
        services.AddSingleton<UrduSynthesizerFactory>((directory, threads) => new MmsVoice(directory, threads));
        services.AddSingleton<UrduVoiceService>();

        _services = services.BuildServiceProvider();
        Resources.Add("Services", _services);

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
