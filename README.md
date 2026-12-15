# Awaaz · آواز

**Offline Urdu speech-to-text for Windows.** You speak Urdu and Awaaz writes it as you talk. Speech recognition runs
on your own computer: no internet connection, no cloud service, and your voice stays on the machine. Only two
optional features use the internet: online translation sends text, and online dictation (off unless you turn it on,
with your own Gemini key) sends the audio of each sentence to be corrected more accurately.

![Dictation screen](docs/screenshots/dictation.png)

*Dictation screen (sample text).*

## Features

- **Live Urdu dictation.** The words appear while you speak, and each sentence is written properly a second
  or two after you pause, on an ordinary laptop CPU.
- **Fully offline.** Speech recognition runs locally with [Whisper](https://github.com/openai/whisper) models
  through whisper.cpp. The internet is only used to download a model, and for online translation and dictation
  when you choose them.
- **Online dictation, optional · آن لائن.** *Offline · Online* on the Dictation tab. Online, while the internet is
  there, each sentence is corrected by Google's Gemini (with your own free API key from Google AI Studio, saved
  encrypted for your Windows account) instead of the model on the computer: it understands unclear audio, such as
  a microphone far from the mouth, and English words mixed into Urdu better. The text still appears at once from
  the model on the computer. Without the internet, or when Gemini fails or its free limit is reached, the computer
  corrects the sentence as before, and Gemini is tried again a little later. The audio of each sentence is sent to
  Google, so it is off unless you turn it on.
- **Picks a model to fit the computer.** Awaaz reads the graphics card memory and RAM and chooses a light,
  CPU-only Urdu model or a larger, more accurate one. In light mode the whole app uses about 330 MB of memory.
- **Correct automatically while speaking.** Text appears at once from the fast model; a larger Urdu model then
  reads finished sentences again in the background, together with their neighbours, and corrects them in place
  a few seconds later. On computers without a strong graphics card it uses the light version of that model,
  which corrects about 30% faster with a few more mistakes. Choosing an accurate model in Settings never makes
  the text lag there: the fast model still writes, and the chosen model corrects.
- **Further accurate Urdu · مزید درست اردو.** After dictating, one click re-reads the whole recording in
  passages of up to 28 seconds with the larger model, which gives it the most context. Sentences you already
  edited are left alone. The large model is downloaded on first use (its light version on computers without a
  strong graphics card), loaded only when needed and unloaded again afterwards. If the full version is on the
  computer, *Further accurate* uses it. It also runs by itself when you stop speaking (Settings can turn that
  off), and gives way as soon as you press the microphone again.
- **Type in any app · کسی بھی ایپ میں لکھیں.** Put the cursor in WhatsApp, Word or a browser, press
  **Ctrl+Shift+Space**, speak, and press it again to stop. Awaaz types the (corrected) Urdu there. Awaaz
  can also start minimized (a shortcut set to "Run: Minimized", for example in the Startup folder); the
  shortcut works without opening its window.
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
  speak into, and it warns when a microphone sends nothing at all, keeps cutting out between sounds (noise
  cancelling), which loses words, or sounds muffled. A microphone far from the mouth or covered loses the
  high sounds of consonants: one whose speech had almost nothing above 1 kHz was misheard by every model, even
  reading whole recordings as carefully as possible ("چلو" as "چنو"). The choice is remembered.
- **Urdu ⇄ English translation · ترجمہ.** The *Translate* tab translates Urdu into English and, with the ⇄ button,
  English into Urdu. By default it uses Google Translate online, which is far more accurate and also understands
  Urdu written in English letters ("aap kaise hain"); the text is sent to Google. With a Gemini key (the one for
  online dictation), *Online · Gemini* translates through Google's official Gemini API instead of the free
  Google Translate endpoint, which is unofficial. It can also translate Urdu into
  English offline, on this computer (the model, 139 MB, is downloaded the first time); without an internet
  connection Awaaz falls back to that. Text is translated as you type, a moment after each pause, and the tab
  shows whether the internet is connected: when it is lost, the text waits and is translated by itself when the
  connection is back. Press *English* on the Dictation tab to translate what you said.
- **Dictionary · لغت.** The *Dictionary* tab looks up words offline, as you type: an Urdu word for its meanings
  in English (also a form of it: "باپوں" finds "باپ", "گئے" finds "جانا"), an English word for the Urdu words
  that mean it, the most common first ("simple": سادہ, then یکتا, سرل…), or Urdu in English letters, spelled
  loosely ("pani", "paani", "kia"). The answer comes first in plain words, with the online translation beside it
  when online translation is on; then each word, with the meaning that matched marked. About 7,900 words and
  30,000 of their forms, from English Wiktionary; how common each word is comes from the offline translation
  model's word pieces. Any word gets a meaning: a form or a misspelling finds the nearest word ("books" → book,
  "simpel" → simple, "خوبصورتی" → خوبصورت), and a word the list does not have is translated instead (online, or
  for Urdu on the computer when there is no internet).
  The speaker button beside a word says it aloud, offline: English words with Windows' English voice, Urdu words
  with Awaaz's Urdu voice (Meta's MMS; Windows has none), a 109 MB download the first time.
- **Other languages.** General Whisper models are available for languages other than Urdu.
- **Windows installer.** A per-user installer (no admin rights needed) with the .NET runtime and the fast Urdu
  model included, so dictation works straight after installing.

| Fix a word | My words |
|---|---|
| ![Fix a word](docs/screenshots/fix-a-word.png) | ![My words](docs/screenshots/my-words.png) |

![Type in any app and voice punctuation settings](docs/screenshots/type-and-punctuation.png)

## Download

The Windows installer is on the [Releases](../../releases) page. It needs no admin rights and includes the fast
Urdu model; the accurate model (874 MB, or its 474 MB light version without a strong graphics card) is downloaded
the first time you press *Further accurate*.

## How it works

```
Microphone ──► pause detection ──► Whisper (fast Urdu model, CPU) ──► text on screen at once
                                         │
                                         └──► finished sentences' audio ──► Whisper (accurate Urdu model on the GPU,
                                                                              or its light version on the CPU)
                                                                              ──► sentences corrected in place

"Further accurate" ──► recorded audio, ≤28 s groups ──► Whisper (accurate Urdu model) ──► corrected text
```

- Audio is captured at 16 kHz and split into utterances at pauses. Each utterance is transcribed as soon as
  it ends, so text keeps up with speech.
- The recorded audio of each utterance is kept in memory, so "Further accurate" can read it again with a larger
  model. Consecutive utterances are re-read together, up to 28 seconds per group: Whisper reads at most
  30 seconds at once, and reading neighbouring sentences together stops words being lost at the cuts.
- Live corrections read sentences together too: all sentences waiting for the accurate model are read as one
  passage, together with the sentences before them up to 12 seconds. Speech is cut at pauses of 0.7 s, so a
  short phrase such as "چلو دیکھتے ہیں" read on its own came out wrong ("چنو"), and right with the sentence
  before it. In *Type in any app* only new sentences are read, since the earlier ones are already typed.
- Passages are read again more carefully than the live text: Whisper's audio window is 1.5x the passage (the
  whole 30 s window for *Further accurate*). A window shrunk to the clip made Whisper stop early on sentences
  read together and drop the rest, and read less accurately. If a passage still comes back with much less text
  than it had, the text is kept as it was.
- Corrections from *My words* and spoken punctuation are applied to both the live text and the corrected text.
- *Type in any app* registers a system-wide shortcut and sends the text as Unicode keyboard input, so Urdu
  arrives correctly whatever keyboard layout is active.
- While you speak, the fast model also reads the sentence so far whenever it has no finished sentence to
  write, so the words show up before the pause (the same model in memory, so the app stays light).
- Speed tuning that made live dictation possible on modest hardware: for the live text the audio window is
  shrunk to the clip length, temperature fallback is off, flash attention is on, output length is capped to
  the clip's length (a reading that loops then ends sooner), and the CPU and GPU are each given the work that
  suits them.

## Models

Awaaz's Urdu models are hosted on Hugging Face:
**[MSohailNawaz/awaaz-urdu-whisper](https://huggingface.co/MSohailNawaz/awaaz-urdu-whisper)**

| Model | Size | Based on | Role |
|---|---|---|---|
| Urdu fast | 264 MB | [khawajaaliarshad/whisper-small-urdu](https://huggingface.co/khawajaaliarshad/whisper-small-urdu) | Live dictation on any computer; ships with the installer |
| Urdu accurate | 874 MB | [whisper-large-v3-turbo](https://huggingface.co/openai/whisper-large-v3-turbo) + [awaaz-se-alfaaz/whisper-turbo-v3-urdu](https://huggingface.co/awaaz-se-alfaaz/whisper-turbo-v3-urdu) | *Further accurate*, and corrections while speaking with a strong graphics card; downloaded on first use there |
| Urdu accurate light | 474 MB | the same as Urdu accurate | Corrections while speaking without a strong graphics card, and *Further accurate* there unless the full version is installed; downloaded on first use there |

They were converted from their Hugging Face checkpoints to ggml and quantized to q8_0 (for the accurate model,
after merging the LoRA adapter into the base model); the light version is the same merged model quantized to
q4_0. The training credit belongs to the original authors.

### How the models compare

The most used public Urdu Whisper models on Hugging Face were tested on the
[FLEURS](https://huggingface.co/datasets/google/fleurs) Urdu test set, read the way Awaaz reads speech (its own
recognizer, on the processor, i7-10700 with 8 threads). The text was compared after removing punctuation and
diacritics and treating spelling variants alike (Arabic and Urdu letter forms, لیے and لئے). On the first 100
clips:

| Model | Size | Words wrong | Letters wrong | Seconds per second of speech |
|---|---|---|---|---|
| **Urdu accurate** (Awaaz, q8_0) | 874 MB | **14.4%** | 4.9% | 0.51 |
| Urdu accurate, q5_0 | 574 MB | 14.9% | 4.9% | 0.63 |
| **Urdu accurate light** (Awaaz, q4_0) | 474 MB | 17.1% | 6.0% | 0.35 |
| kingabzpro/whisper-large-v3-urdu | 1657 MB | 21.3% | 8.8% | 1.54 |
| abdullah090809/whisper-medium-ur | 823 MB | 22.6% | 8.7% | 0.48 |
| ihanif/whisper-medium-urdu | 823 MB | 23.4% | 8.3% | 0.45 |
| **Urdu fast** (Awaaz, khawajaaliarshad/whisper-small-urdu) | 264 MB | **25.0%** | 9.1% | 0.15 |
| abdullah090809/whisper-small-urdu ¹ | 264 MB | 25.2% | 8.6% | 0.17 |
| kingabzpro/whisper-large-v3-turbo-urdu | 874 MB | 25.2% | 10.0% | 0.49 |
| openai/whisper-large-v3-turbo (not trained on Urdu) | 874 MB | 26.5% | 12.3% | 0.52 |
| abeeranajam31/whisper-small-urdu-v2 | 264 MB | 26.6% | 11.0% | 0.17 |
| sajjadathar/whisper-small-ur | 264 MB | 27.3% | 9.3% | 0.17 |
| sny2ksa/whisper-urdu-ultimate-hybrid-v2 | 264 MB | 27.4% | 9.7% | 0.16 |
| r4fo/whisper-small-urdu-kathbath | 264 MB | 30.3% | 10.8% | 0.15 |
| AbaidurRehmam/whisper-small-urdu-v1 | 264 MB | 32.3% | 11.6% | 0.16 |
| openai/whisper-small (not trained on Urdu) | 264 MB | 37.8% | 14.1% | 0.17 |
| kingabzpro/whisper-base-urdu-full | 82 MB | 38.1% | 14.4% | 0.06 |
| Aly116/whisper-small-ur ² | 264 MB | 87% | 61% | 1.35 |

¹ Trained on FLEURS's training clips, which favours it on this test. ² Repeats itself; stopped after 31 clips.
Models other than Awaaz's were quantized to q8_0.

On all 299 clips: Urdu accurate 16.4% of words wrong, its light version 18.7%, Urdu fast 25.9% (the FLEURS-trained
small model 25.7%). With 4 threads, closer to an ordinary laptop, Urdu accurate took 0.67 s per second of speech,
the light version 0.45 s, the q5_0 version 0.88 s and Urdu fast 0.18 s. Urdu accurate was clearly the best and
Urdu fast was as good as any small model, so both stay; q4_0 is the version that pays off on the processor (q5_0
saves memory but reads slower there).
Not tested: [Urdu Sukhan](https://huggingface.co/Loudness-ai/urdu-sukhan-asr-v1), a turbo model that reports 16.2%
on FLEURS, because it is only available on request and for non-commercial use.

Online translation uses Google Translate through its free web endpoint, which needs no account but is unofficial,
so Google may limit or change it. Offline translation uses
[Helsinki-NLP/opus-mt-ur-en](https://huggingface.co/Helsinki-NLP/opus-mt-ur-en) (OPUS-MT, Apache-2.0) in an int8 ONNX
export, run with ONNX Runtime and hosted in
[MSohailNawaz/awaaz-opus-mt-ur-en](https://huggingface.co/MSohailNawaz/awaaz-opus-mt-ur-en). It is good on plain and
news-like sentences and gets
some everyday phrases wrong.

The Dictionary's Urdu voice is Meta's MMS text-to-speech for Urdu in Urdu script
([facebook/mms-tts-urd-script_arabic](https://huggingface.co/facebook/mms-tts-urd-script_arabic), VITS, 16 kHz,
CC BY-NC 4.0: free use only, so Awaaz may not be sold with it), in the ONNX export of
[willwade/mms-tts-multilingual-models-onnx](https://huggingface.co/willwade/mms-tts-multilingual-models-onnx), run with
ONNX Runtime (109 MB, downloaded the first time a speaker button is pressed). A word said on its own loses its first
sound, so Awaaz has it say "یہ لفظ … ہے" and cuts the word out, using how long the model says each letter.

## Tech stack

- **C# / .NET 10**
- **WPF** window hosting a **Blazor** UI through BlazorWebView (WebView2)
- **Razor Class Library** for the UI, so it can be reused by a future .NET MAUI mobile app
- **Whisper.net** (whisper.cpp) with **Vulkan** GPU support
- **NAudio** for microphone capture
- **Python** (PyTorch, whisper.cpp scripts) for model conversion and quantization
- **Gemini API** (`gemini-flash-latest`, generateContent with the audio inline) for online dictation; the key is kept
  with Windows data protection (DPAPI)
- **Google Translate** for online translation; **ONNX Runtime** and **Microsoft.ML.Tokenizers** (SentencePiece) for
  offline translation
- **Meta MMS** (CC BY-NC 4.0) for the Urdu voice, with ONNX Runtime; Windows' own voices (`speechSynthesis`) for
  English
- **Wiktionary** (CC BY-SA 4.0, extracted by [kaikki.org](https://kaikki.org/dictionary/Urdu/)) for the dictionary's
  word list, kept compressed inside `Awaaz.Core` (370 KB)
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
| `tools/DictionaryBuilder` | Builds the dictionary's word list (`src/Awaaz.Core/Data/ur-en.json.gz`) from Wiktionary |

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

Inno Setup can also be used without installing it: run its setup with
`/PORTABLE=1 /CURRENTUSER /DIR=<folder>` (no uninstaller, icons or file associations), then pass
`-Iscc <folder>\ISCC.exe` to the build script.

## Next work

**In progress: better live accuracy on ordinary laptops.** The fast model writes text at once but makes more
mistakes; the accurate model corrects it, but on a laptop running on battery the corrections can arrive tens
of seconds after the speech. Next steps:

- ~~Benchmark the other public Urdu Whisper models (small and turbo fine-tunes) on the FLEURS Urdu test set for
  both accuracy and speed, and switch to the best fast model and the best accurate model.~~ Done: no other model
  clearly beat Awaaz's two (see [How the models compare](#how-the-models-compare)).
- ~~Give the live corrections more context: re-read neighbouring sentences together, as *Further accurate*
  does, so words are not lost where one sentence ends and the next begins.~~ Done; still to be measured on a
  laptop running on battery.
- ~~Try lighter quantization (q5/q4) of the accurate model, so it runs faster and uses less memory.~~ Done: the
  q4_0 version corrects while speaking on computers without a strong graphics card; q5_0 was not faster there.
- Measure the light corrections on a laptop running on battery.
- With a strong graphics card the accurate model itself writes the text, and nothing reads sentences again
  with their neighbours, so short phrases miss that context. The same model could re-read each short sentence
  with the ones before it there.
- ~~Starting Awaaz minimized (for example from a shortcut set to "Run: Minimized") crashes it: the WebView2
  control cannot create its graphics device for a minimized window.~~ Fixed: the window is restored hidden
  while the page loads, then minimized again. Starting no longer takes the focus away either.
- Since no public small Urdu model beats the fast one, a better live draft would have to be trained: for example
  whisper-small fine-tuned on more Urdu speech, or taught by the accurate model (distillation).

**Testing before the 1.3.0 release is final:** *Type in any app* in Notepad, WhatsApp and Word, the
spoken-punctuation words as Whisper actually spells them, and the installer on a computer without Awaaz.
~~The light accurate model (`ggml-turbo-urdu-awaaz-q4_0.bin`) on the Hugging Face repo, which computers without a
strong graphics card download.~~ Done: it is there, the same file that was tested (same size and SHA-256).

**Later:**

- ~~Urdu → English translation~~ Done: online both ways (Google Translate), offline Urdu → English (OPUS-MT).
  ~~An official API, since the free Google Translate endpoint is unofficial~~ Done: *Online · Gemini*, with the
  user's own Gemini key. Next: a more accurate offline model that also does English → Urdu (IndicTrans2, MIT, is a
  candidate).
  The offline model files are now downloaded from Awaaz's own Hugging Face repo,
  [MSohailNawaz/awaaz-opus-mt-ur-en](https://huggingface.co/MSohailNawaz/awaaz-opus-mt-ur-en).
- ~~English–Urdu dictionary~~ Done: offline, about 7,900 words from Wiktionary, and *Meaning* on the Dictation
  tab looks up a word of the dictated text. Next: more words (a larger word list with a clear license)
- Android app (.NET MAUI), reusing the existing UI library
- A signed installer, so Windows SmartScreen does not warn on install

## Author

Built by **Sohail Nawaz**.
