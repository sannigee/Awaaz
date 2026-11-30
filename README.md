# Awaaz · آواز

**Offline Urdu speech-to-text for Windows.** You speak Urdu and Awaaz writes it as you talk. Speech recognition runs
on your own computer: no internet connection, no cloud service, and your voice never leaves the machine. Only
online translation, which can be switched off, sends text over the internet.

![Dictation screen](docs/screenshots/dictation.png)

*Dictation screen (sample text).*

## Features

- **Live Urdu dictation.** Text appears about 2 seconds after you speak, on an ordinary laptop CPU.
- **Fully offline.** Speech recognition runs locally with [Whisper](https://github.com/openai/whisper) models
  through whisper.cpp. The internet is only used to download a model, and for online translation.
- **Picks a model to fit the computer.** Awaaz reads the graphics card memory and RAM and chooses a light,
  CPU-only Urdu model or a larger, more accurate one. In light mode the whole app uses about 330 MB of memory.
- **Correct automatically while speaking.** Text appears at once from the fast model; a larger Urdu model then
  reads finished sentences again in the background, together with their neighbours, and corrects them in place
  a few seconds later.
- **Further accurate Urdu · مزید درست اردو.** After dictating, one click re-reads the whole recording in
  passages of up to 28 seconds with the larger model, which gives it the most context. Sentences you already
  edited are left alone. The large model is downloaded on first use, loaded only when needed and unloaded
  again afterwards.
- **Type in any app · کسی بھی ایپ میں لکھیں.** Put the cursor in WhatsApp, Word or a browser, press
  **Ctrl+Shift+Space**, speak, and press it again to stop. Awaaz types the (corrected) Urdu there.
- **Voice punctuation.** Say "فل سٹاپ", "سوالیہ نشان", "کوما", "نئی لائن" or "نیا پیراگراف" (or the
  English words) to write ۔ ؟ ، or a line break.
- **My words · میرے الفاظ.** Teach Awaaz the words it gets wrong, such as names. Select the word, press
  *Fix a word*, type the right spelling, and it is corrected from then on.
- **Urdu keyboard · اردو کی بورڈ.** When the cursor is in one of Awaaz's Urdu fields (the text, *Fix a word*,
  *My words*), the keyboard switches to Urdu by itself, and back when the cursor leaves. If Windows has no Urdu
  keyboard installed, Awaaz shows its own Urdu keys on screen instead. They can be closed, and brought back
  with the *Urdu keyboard* button at the bottom. They stay while you click buttons, so the page does not jump.
- **Choose the microphone.** The Dictation tab shows which microphone Awaaz listens to (the Windows default
  unless you pick another) with a meter that moves when it hears you, so it is easy to tell which one to
  speak into, and it warns when a microphone sends nothing at all or keeps cutting out between sounds (noise
  cancelling), which loses words. The choice is remembered.
- **Urdu ⇄ English translation · ترجمہ.** The *Translate* tab translates Urdu into English and, with the ⇄ button,
  English into Urdu. By default it uses Google Translate online, which is far more accurate and also understands
  Urdu written in English letters ("aap kaise hain"); the text is sent to Google. It can also translate Urdu into
  English offline, on this computer (the model, 139 MB, is downloaded the first time); without an internet
  connection Awaaz falls back to that. Text is translated as you type, a moment after each pause, and the tab
  shows whether the internet is connected: when it is lost, the text waits and is translated by itself when the
  connection is back. Press *English* on the Dictation tab to translate what you said.
- **Other languages.** General Whisper models are available for languages other than Urdu.
- **Windows installer.** A per-user installer (no admin rights needed) with the .NET runtime and the fast Urdu
  model included, so dictation works straight after installing.

| Fix a word | My words |
|---|---|
| ![Fix a word](docs/screenshots/fix-a-word.png) | ![My words](docs/screenshots/my-words.png) |

![Type in any app and voice punctuation settings](docs/screenshots/type-and-punctuation.png)

## Download

The Windows installer is on the [Releases](../../releases) page. It needs no admin rights and includes the fast
Urdu model; the accurate model (874 MB) is downloaded the first time you press *Further accurate*.

## How it works

```
Microphone ──► pause detection ──► Whisper (fast Urdu model, CPU) ──► text on screen at once
                                         │
                                         └──► finished sentences' audio ──► Whisper (accurate Urdu model, GPU if any)
                                                                              ──► sentences corrected in place

"Further accurate" ──► recorded audio, ≤28 s groups ──► Whisper (accurate Urdu model) ──► corrected text
```

- Audio is captured at 16 kHz and split into utterances at pauses. Each utterance is transcribed as soon as
  it ends, so text keeps up with speech.
- The recorded audio of each utterance is kept in memory, so "Further accurate" can read it again with a larger
  model. Consecutive utterances are re-read together, up to 28 seconds per group: Whisper reads at most
  30 seconds at once, and reading neighbouring sentences together stops words being lost at the cuts.
- Live corrections read sentences together too: all sentences waiting for the accurate model are read as one
  passage, and a short sentence also takes the one before it along, which costs almost nothing because Whisper
  reads at least about 9 seconds of audio at a time anyway. In *Type in any app* only new sentences are read,
  since the earlier ones are already typed.
- Corrections from *My words* and spoken punctuation are applied to both the live text and the corrected text.
- *Type in any app* registers a system-wide shortcut and sends the text as Unicode keyboard input, so Urdu
  arrives correctly whatever keyboard layout is active.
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

Online translation uses Google Translate through its free web endpoint, which needs no account but is unofficial,
so Google may limit or change it. Offline translation uses
[Helsinki-NLP/opus-mt-ur-en](https://huggingface.co/Helsinki-NLP/opus-mt-ur-en) (OPUS-MT, Apache-2.0) in an int8 ONNX
export, run with ONNX Runtime. It is good on plain and news-like sentences and gets
some everyday phrases wrong.

## Tech stack

- **C# / .NET 10**
- **WPF** window hosting a **Blazor** UI through BlazorWebView (WebView2)
- **Razor Class Library** for the UI, so it can be reused by a future .NET MAUI mobile app
- **Whisper.net** (whisper.cpp) with **Vulkan** GPU support
- **NAudio** for microphone capture
- **Python** (PyTorch, whisper.cpp scripts) for model conversion and quantization
- **Google Translate** for online translation; **ONNX Runtime** and **Microsoft.ML.Tokenizers** (SentencePiece) for
  offline translation
- **Inno Setup** for the Windows installer

## Project structure

| Folder | Contents |
|---|---|
| `src/Awaaz.Core` | Dictation session, model choice, settings, word corrections; no UI or platform code |
| `src/Awaaz.Speech` | Whisper.net speech recognizer |
| `src/Awaaz.Translation` | Urdu → English translator (Marian model on ONNX Runtime) |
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

## Next work

**In progress: better live accuracy on ordinary laptops.** The fast model writes text at once but makes more
mistakes; the accurate model corrects it, but on a laptop running on battery the corrections can arrive tens
of seconds after the speech. Next steps:

- Benchmark the other public Urdu Whisper models (small and turbo fine-tunes) on the FLEURS Urdu test set for
  both accuracy and speed, and switch to the best fast model and the best accurate model.
- ~~Give the live corrections more context: re-read neighbouring sentences together, as *Further accurate*
  does, so words are not lost where one sentence ends and the next begins.~~ Done; still to be measured on a
  laptop running on battery.
- Try lighter quantization (q5/q4) of the accurate model, so it runs faster and uses less memory.

**Testing before the 1.2.0 release is final:** *Type in any app* in Notepad, WhatsApp and Word, and the
spoken-punctuation words as Whisper actually spells them.

**Later:**

- ~~Urdu → English translation~~ Done: online both ways (Google Translate), offline Urdu → English (OPUS-MT).
  Next: the official Google Cloud Translation API (with a key) for the released app, since the free endpoint is
  unofficial; a more accurate offline model that also does English → Urdu (IndicTrans2, MIT, is a candidate); and
  copying the offline model files to Awaaz's own Hugging Face repo
- English–Urdu dictionary
- Android app (.NET MAUI), reusing the existing UI library
- A signed installer, so Windows SmartScreen does not warn on install

## Author

Built by **Sohail Nawaz**.
