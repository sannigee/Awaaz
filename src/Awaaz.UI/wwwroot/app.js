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
};
