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

    // Tells the app when the cursor enters or leaves a field for Urdu text (marked data-keyboard="ur"),
    // so it can switch the keyboard to Urdu, or show its own Urdu keyboard.
    watchUrduFields(app) {
        const isUrdu = el => el instanceof Element && el.matches('[data-keyboard="ur"]');
        let inUrdu = false;
        const report = urdu => {
            if (urdu === inUrdu) return;
            inUrdu = urdu;
            app.invokeMethodAsync("UrduFieldFocused", urdu);
        };
        document.addEventListener("focusin", e => report(isUrdu(e.target)));
        // Moving straight to another Urdu field keeps the Urdu keyboard. Leaving Awaaz also counts as leaving.
        document.addEventListener("focusout", e => { if (!isUrdu(e.relatedTarget)) report(false); });

        // On-screen keys write into the field that has the cursor. Acting on mousedown and cancelling it
        // keeps the cursor in that field, and inserting as typed text keeps undo working.
        // Buttons marked data-keep-focus (showing and closing the keys) also leave the cursor where it is.
        document.addEventListener("mousedown", e => {
            if (!(e.target instanceof Element)) return;
            if (e.target.closest("[data-keep-focus]")) e.preventDefault();
            const key = e.target.closest(".osk-key");
            if (!key) return;
            e.preventDefault();
            if (key.dataset.key === "backspace") document.execCommand("delete");
            else document.execCommand("insertText", false, key.dataset.key);
        });
    },
};
