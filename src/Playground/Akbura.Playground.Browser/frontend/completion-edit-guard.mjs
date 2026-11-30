/** Monaco keeps old suggestions visible during incomplete-list requeries. */
export class CompletionEditGuard {
    #lists = new Set();
    #visible;
    #hide;
    #retry;

    constructor(isVisible, hide, retry) {
        this.#visible = isVisible;
        this.#hide = hide;
        this.#retry = retry;
    }

    publish(file, items) {
        if (!items.some(item => item.additionalTextEdits?.length)) return { dispose() {} };
        const list = { file, items };
        this.#lists.add(list);
        return { dispose: () => this.#lists.delete(list) };
    }

    invalidate(example) {
        let retry;
        for (const list of this.#lists) {
            if (list.file.example !== example) continue;
            // SuggestController retains these item objects. Remove old source-coordinate edits
            // before a queued acceptance can apply them to a newer version.
            for (const item of list.items) item.additionalTextEdits = [];
            this.#lists.delete(list);
            if (this.#visible(list.file)) retry = list.file;
        }
        if (retry) {
            this.#hide();
            this.#retry(retry);
        }
    }
}
