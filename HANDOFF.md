# Awaaz: handoff

Where the work stands, so a new session can continue without re-reading old chats. Replace stale lines; git keeps
the history. Personal project of Sohail (not Sukna work: no ticket, no worklog). Reply to the user in Roman Urdu.

## What it is
Offline Urdu speech-to-text for Windows: "Awaaz by Sohail". Public repo https://github.com/sannigee/Awaaz (branch
`main`). See README.md for features, model comparison and the "Next work" list.

- .NET 10. WPF host `src/Awaaz.Desktop` with BlazorWebView; UI in the Razor class library `src/Awaaz.UI` (kept
  host-neutral for a later MAUI app); logic in `src/Awaaz.Core`; translation in `src/Awaaz.Translation`.
- Whisper.net 1.9.1 (whisper.cpp) with Vulkan, NAudio, Inno Setup installer in `installer/`.
- Build `dotnet build Awaaz.slnx`, run `dotnet run --project src/Awaaz.Desktop`. `nuget.config` restores from
  nuget.org only.

## Models
Hosted on the public Hugging Face repo https://huggingface.co/MSohailNawaz/awaaz-urdu-whisper. The app downloads
them itself into `%LOCALAPPDATA%\Awaaz\models` (no SHA-256 check in the app); never copy them there by hand.

| File | Bytes | SHA-256 | Role |
|---|---|---|---|
| ggml-small-urdu-q8_0.bin | 264464624 | 9ab62449… | Urdu fast: live text; ships in the installer |
| ggml-turbo-urdu-awaaz-q8_0.bin | 874188075 | 24eefde3… | Urdu accurate, with a strong graphics card |
| ggml-turbo-urdu-awaaz-q4_0.bin | 473992235 | 82b826de… | Urdu accurate light, on the processor |

- The q4_0 file was made on the user's other PC and uploaded on 2026-12-08 (HF commit 80ff5a8). Keep that file:
  re-quantizing here with ggml's q4_0 reference gives the same size but a different hash.
- Conversion tooling on this PC: `C:\Users\sanig\awconv` (venv, `convert-h5-to-ggml.py`, `merge_lora.py`,
  `quantize_q8.py`, `quantize_q4.py`). Re-converting the merged model reproduces the published q8_0 byte for byte.
- The model card lists all three files with the FLEURS comparison and SHA-256s (updated 2026-12-08).
- Offline translation (OPUS-MT ur→en, int8 ONNX, 4 files, 139 MB) comes from Awaaz's own repo
  https://huggingface.co/MSohailNawaz/awaaz-opus-mt-ur-en, pinned in `Translation.cs` to commit 740e9f0: an unchanged
  copy of fintutto/opus-mt-ur-en (commit 034699e), so the app no longer depends on that third-party repo.

## State (2026-12-09)
- Version 1.3.0, builds clean. Version lives in `src/Awaaz.Desktop/Awaaz.Desktop.csproj` and `installer/Awaaz.iss`;
  keep both in step. Settings > About shows it.
- Built:
  - live dictation with Urdu fast, auto-corrected by the accurate model, and "Further accurate" (runs by itself
    when speaking stops)
  - My words (word fixes), typing into any app (global shortcut, default Ctrl+Shift+Space), voice punctuation
  - offline Urdu to English translation (online both ways) and an on-screen Urdu keyboard
  - microphone picker with muffled and silent microphone warnings
  - Dictionary tab: offline Urdu–English word list, 7,880 words and 30,000 forms from
    English Wiktionary via kaikki.org (CC BY-SA 4.0), embedded in Awaaz.Core as `Data/ur-en.json.gz` (397 KB);
    `tools/DictionaryBuilder` rebuilds it (needs the kaikki download and OPUS-MT's `source.spm`, whose piece
    scores give each word's commonness for ranking). Searches Urdu (also inflected forms), loose Roman Urdu and
    English; shows the answer first, plus the online translation when online translation is on.
    Speaker buttons: English with WebView2's `speechSynthesis` (the Windows OneCore
    voices; English only on this PC). Urdu with Meta's MMS VITS voice (`UrduVoiceService` in Core, `MmsVoice` in
    Awaaz.Translation; 109 MB ONNX from willwade/mms-tts-multilingual-models-onnx pinned at 4f49fc2, CC BY-NC 4.0,
    downloaded on the first Urdu click), played as a WAV data: URL. A single word is said inside "یہ لفظ … ہے"
    and cut out by the model's per-token durations: alone it lost its first sound. Checked with Whisper (small):
    پانی، محبت، زندگی heard right, شکریہ as شکریے, کتاب wrong; whole sentences right. The user listened and approved it.
    Windows has no Urdu voice; Gemini TTS lists no Urdu; a Hindi-voice route (Devanagari) was built, then
    dropped for this at the user's choice (2026-12-15). Sound needs a click or key press in the window first
    ("not-allowed"; CDP tests need `userGesture`). Later: copy the voice to Awaaz's own Hugging Face repo, as
    was done for OPUS-MT (`hf` needs a new login).
  - Online dictation: Offline · Online on the Dictation tab; online, each sentence
    is corrected by Gemini (`OnlineSpeech`, `gemini-flash-latest` via generateContent, the user's own key kept
    with DPAPI in `%LOCALAPPDATA%\Awaaz\secrets`), else by the accurate model here; after an error Gemini is
    paused 30-60 s. Tested with a wrong key (fallback works); not yet with a real key. The same key gives
    *Online · Gemini* on the Translate tab (`GeminiTranslator`, chosen by `ChosenOnlineTranslator`), the official
    alternative to the free Google Translate endpoint; a refusal falls back to offline Urdu → English.
- GitHub release v1.2.0 is still a pre-release; no 1.3.0 release yet. The user put the release on hold on
  2026-12-09 to finish the app first; `dist\release-1.3.0-url.txt` on the other PC opens a prefilled release page.

## Next steps and open questions
- Microphone test on the other PC (2026-12-09): its EKSA H12E headset (the Windows default) sends exact digital
  silence 60-100% of the time, so the text came out wrong; the AUKEY PC-LM5 USB table mic works but sounds
  muffled unless it is close to the mouth (brightness 0.010-0.020; 0.118 when close). Awaaz is set to the AUKEY.
- Voice punctuation, from that test: Urdu accurate writes "سوالیہ نشان" as "سوالیاں نشان" / "سوال یا نشان", and
  a muffled "فل سٹاپ" as "پول اسٹاف"; those are now commands (d76423b). Still to test: typing into other apps,
  and the punctuation words with the microphone close.
- Auto-correct on the charger and on battery is still to be measured.
- The user's microphones on the other PC give poor audio (see above: almost nothing above 2-4 kHz, SNR 12-17 dB),
  which is why they asked for online dictation. Next: the user adds a Gemini key in Settings and compares online
  and offline on the same speech (the diagnostics log shows `model=gemini:<model>` per corrected passage).
- On this PC (no strong graphics card), check that "Further accurate" downloads the q4_0 file from Hugging Face.
- On the other PC (user csvde), the gitignored `dist\` folder holds the installer `Awaaz-Setup-1.3.0.exe` (built
  on 2026-12-10, before the speaker buttons and the 10.0.16 packages: rebuild it before the release) and
  `release-notes-1.3.0.md` for the GitHub release. The release is made there: attaching the installer needs that file.
- The old Hugging Face token "AwaazApp" was revoked on 2026-12-09; `hf` on this PC needs a new login.
- Not tested: Urdu Sukhan (gated, non-commercial). No code license for now (the user decided on 2026-12-09 to
  leave it; MIT is the option discussed).

## Rules and decisions
- Commit, push or release only when the user asks in that session. Repo-local git identity: Sohail Nawaz
  <sani.g252@gmail.com>; never the global (work) identity. `gh` (sannigee) and `hf` (MSohailNawaz) are logged in.
- Tests never kill the user's apps or send keystrokes to other apps; the user tests those by hand. Back up
  `%LOCALAPPDATA%\Awaaz\settings.json` around UI tests.
- Debug builds: `AWAAZ_TEST_AUDIO=<wav>` replaces the microphone; drive the UI over CDP with
  `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333`.
- Long Whisper runs started from Claude's tools on this laptop (4 cores) end the Claude session (tool exit code 4,
  child processes die); the cause is not proven. Let the user run benchmarks, or keep runs to a few clips.
