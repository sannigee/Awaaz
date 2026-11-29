# Awaaz · آواز

**Offline Urdu speech-to-text for Windows.** You speak Urdu and Awaaz writes it as you talk. Everything runs on
your own computer: no internet connection, no cloud service, and your voice never leaves the machine.

![Dictation screen](docs/screenshots/dictation.png)

*Dictation screen (sample text).*

## Features

- **Live Urdu dictation.** Text appears about 2 seconds after you speak, on an ordinary laptop CPU.
- **Fully offline.** Speech recognition runs locally with [Whisper](https://github.com/openai/whisper) models
  through whisper.cpp. The internet is only used once, to download a model.
- **Picks a model to fit the computer.** Awaaz reads the graphics card memory and RAM and chooses a light,
  CPU-only Urdu model or a larger, more accurate one. In light mode the whole app uses about 330 MB of memory.
- **Further accurate Urdu · مزید درست اردو.** After dictating, one click re-reads the recorded audio with a
  larger Urdu model and corrects the text in place. Sentences you already edited are left alone. The large
  model is downloaded on first use, loaded only when needed and unloaded again afterwards.
- **My words · میرے الفاظ.** Teach Awaaz the words it gets wrong, such as names. Select the word, press
  *Fix a word*, type the right spelling, and it is corrected from then on.
- **Other languages.** General Whisper models are available for languages other than Urdu.
- **Windows installer.** A per-user installer (no admin rights needed) with the .NET runtime and the fast Urdu
  model included, so dictation works straight after installing.

| Fix a word | My words |
|---|---|
| ![Fix a word](docs/screenshots/fix-a-word.png) | ![My words](docs/screenshots/my-words.png) |

## How it works

```
Microphone ──► voice activity / chunking ──► Whisper (fast Urdu model, CPU) ──► text on screen
                                                                                    │
"Further accurate" ──► recorded audio, ≤28 s groups ──► Whisper (accurate Urdu model) ──► corrected text
```

- Audio is captured at 16 kHz and split into utterances at pauses. Each utterance is transcribed as soon as
  it ends, so text keeps up with speech.
- The recorded audio of each utterance is kept in memory, so "Further accurate" can read it again with a larger
  model. Consecutive utterances are re-read together, up to 28 seconds per group: Whisper reads at most
  30 seconds at once, and reading neighbouring sentences together stops words being lost at the cuts.
- Corrections from *My words* are applied to both the live text and the corrected text.
- Speed tuning that made live dictation possible on modest hardware: the audio window is shrunk to the clip
  length, temperature fallback is off, flash attention is on, output length is capped, and the CPU and GPU
  are each given the work that suits them.

## Models

The two Urdu models are hosted on Hugging Face:
**[MSohailNawaz/awaaz-urdu-whisper](https://huggingface.co/MSohailNawaz/awaaz-urdu-whisper)**

| Model | Size | Based on | Role |
|---|---|---|---|
| Urdu fast | 264 MB | [khawajaaliarshad/whisper-small-urdu](https://huggingface.co/khawajaaliarshad/whisper-small-urdu) | Live dictation on any computer; ships with the installer |
| Urdu accurate | 874 MB | [whisper-large-v3-turbo](https://huggingface.co/openai/whisper-large-v3-turbo) + [awaaz-se-alfaaz/whisper-turbo-v3-urdu](https://huggingface.co/awaaz-se-alfaaz/whisper-turbo-v3-urdu) | "Further accurate" pass; downloaded on first use |

Both were converted from their Hugging Face checkpoints to ggml and quantized to q8_0 (for the accurate model,
after merging the LoRA adapter into the base model). The training credit belongs to the original authors.

## Tech stack

- **C# / .NET 10**
- **WPF** window hosting a **Blazor** UI through BlazorWebView (WebView2)
- **Razor Class Library** for the UI, so it can be reused by a future .NET MAUI mobile app
- **Whisper.net** (whisper.cpp) with **Vulkan** GPU support
- **NAudio** for microphone capture
- **Python** (PyTorch, whisper.cpp scripts) for model conversion and quantization
- **Inno Setup** for the Windows installer

## Project structure

| Folder | Contents |
|---|---|
| `src/Awaaz.Core` | Dictation session, model choice, settings, word corrections; no UI or platform code |
| `src/Awaaz.Speech` | Whisper.net speech recognizer |
| `src/Awaaz.UI` | Razor components shared by the desktop app and a future mobile app |
| `src/Awaaz.Desktop` | WPF host, microphone capture, Windows hardware detection |
| `installer` | Inno Setup script and build script for the installer |

## Building

Requirements: Windows 10 (1809) or later, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and the
WebView2 runtime (already included in Windows 11).

```sh
dotnet build Awaaz.slnx
dotnet run --project src/Awaaz.Desktop
```

On first run, Awaaz offers to download a speech model.

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and put the Urdu fast model in
`%LOCALAPPDATA%\Awaaz\models`, then run:

```powershell
./installer/build-installer.ps1    # writes dist/Awaaz-Setup-<version>.exe
```

## Roadmap

- Urdu ↔ English translation
- English–Urdu dictionary
- Mobile app (.NET MAUI), reusing the existing UI library
- Typing directly into other apps

## Author

Built by **Sohail Nawaz**.
