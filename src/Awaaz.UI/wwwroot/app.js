window.awaaz = {
    scrollToEnd(element) {
        if (element) element.scrollTop = element.scrollHeight;
    },
    // The text selected in a textarea (it keeps its selection after a button is clicked).
    selectedText(element) {
        if (!element) return "";
        return element.value.substring(element.selectionStart, element.selectionEnd);
    },
    focus(element) {
        if (element) element.focus();
    },
    // The selected text of a textarea, or else the word the cursor is in.
    selectedWord(element) {
        if (!element) return "";
        const text = element.value, start = element.selectionStart, end = element.selectionEnd;
        if (end > start) return text.substring(start, end);
        const stop = /[\s۔،؟.,?!;:"“”'()]/;
        let from = start, to = start;
        while (from > 0 && !stop.test(text[from - 1])) from--;
        while (to < text.length && !stop.test(text[to])) to++;
        return text.substring(from, to);
    },

    // Tells the app when the cursor enters or leaves a field for Urdu text (marked data-keyboard="ur"),
    // so it can switch the keyboard to Urdu, and when the user moves on to a field for other text, which
    // is when Awaaz's own Urdu keys go away. Clicking a button does not hide them: the page would jump
    // under the mouse, and the click could land on something else.
    watchUrduFields(app) {
        const isUrdu = el => el instanceof Element && el.matches('[data-keyboard="ur"]');
        const isTextField = el => el instanceof Element &&
            el.matches('textarea, [contenteditable="true"], input:not([type]), input[type="text"], input[type="search"]');
        let inUrdu = false;
        let lastUrduField = null;
        const report = urdu => {
            if (urdu === inUrdu) return;
            inUrdu = urdu;
            app.invokeMethodAsync("UrduFieldFocused", urdu);
        };
        document.addEventListener("focusin", e => {
            report(isUrdu(e.target));
            if (isUrdu(e.target)) {
                lastUrduField = e.target;
            } else if (isTextField(e.target)) {
                lastUrduField = null;
                app.invokeMethodAsync("OtherTextFieldFocused");
            }
        });
        // Moving straight to another Urdu field keeps the Urdu keyboard. Leaving Awaaz also counts as leaving.
        document.addEventListener("focusout", e => { if (!isUrdu(e.relatedTarget)) report(false); });

        // On-screen keys write into the Urdu field last used (the cursor comes back to it if a button was
        // clicked meanwhile). Acting on mousedown and cancelling it keeps the cursor in that field, and
        // inserting as typed text keeps undo working. Buttons marked data-keep-focus (showing and closing
        // the keys) also leave the cursor where it is.
        document.addEventListener("mousedown", e => {
            if (!(e.target instanceof Element)) return;
            if (e.target.closest("[data-keep-focus]")) e.preventDefault();
            const key = e.target.closest(".osk-key");
            if (!key) return;
            e.preventDefault();
            const field = isUrdu(document.activeElement) ? document.activeElement : lastUrduField;
            if (!field || !field.isConnected || !isUrdu(field)) return;
            if (document.activeElement !== field) field.focus();
            if (key.dataset.key === "backspace") document.execCommand("delete");
            else document.execCommand("insertText", false, key.dataset.key);
        });
    },

    // Says English text with a Windows voice (Windows has no Urdu one: Urdu comes as sound, see playSound).
    // Resolves when it has been said: "said", "stopped" when another word started, "no-voice", or the error
    // ("not-allowed" until the user has clicked or typed in the window).
    async speak(text, lang) {
        awaaz.stopSpeaking();
        const synth = window.speechSynthesis;
        if (!synth) return "no-voice";
        let voices = synth.getVoices();
        if (voices.length === 0) {
            // The list comes in a moment after the page starts.
            await new Promise(resolve => {
                synth.addEventListener("voiceschanged", resolve, { once: true });
                setTimeout(resolve, 1500);
            });
            voices = synth.getVoices();
        }
        const all = voices.filter(v => v.lang.toLowerCase().startsWith(lang));
        const voice = all.find(v => v.localService) ?? all[0];
        if (!voice) return "no-voice";
        return await new Promise(resolve => {
            const words = new SpeechSynthesisUtterance(text);
            words.voice = voice;
            words.lang = voice.lang;
            words.rate = 0.85;   // a little slower than talking, to hear each sound
            words.onend = () => resolve("said");
            words.onerror = e => resolve(e.error === "interrupted" || e.error === "canceled" ? "stopped" : e.error || "error");
            synth.speak(words);
        });
    },

    // Plays a sound (a data: URL of a WAV file, from the Urdu voice). Resolves like speak.
    playSound(url) {
        awaaz.stopSpeaking();
        return new Promise(resolve => {
            const audio = new Audio(url);
            let finished = false;
            const done = result => {
                if (finished) return;
                finished = true;
                if (awaaz.sound === audio) awaaz.sound = null;
                resolve(result);
            };
            audio.stopNow = () => { audio.pause(); done("stopped"); };
            awaaz.sound = audio;
            audio.onended = () => done("said");
            audio.onerror = () => done("error");
            audio.play().catch(e => done(e.name === "NotAllowedError" ? "not-allowed" : "error"));
        });
    },
    sound: null,

    stopSpeaking() {
        window.speechSynthesis?.cancel();
        awaaz.sound?.stopNow();
    },

    // Keeps the field with the cursor in view when the on-screen keys take part of the window.
    revealFocused() {
        const field = document.activeElement;
        if (field instanceof Element && field !== document.body) field.scrollIntoView({ block: "nearest" });
    },
};
