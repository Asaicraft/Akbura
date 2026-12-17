/** Monaco and Roslyn offsets both count UTF-16 code units, including CR/LF and surrogate pairs. */
export function minimalChange(previous, current) {
    let start = 0;
    while (start < previous.length && start < current.length && previous[start] === current[start]) start++;
    if (start === previous.length && start === current.length) return [];
    // Offsets remain UTF-16, but JSON must not carry half of a surrogate pair.
    if (splitsSurrogatePair(previous, start) || splitsSurrogatePair(current, start)) start--;
    let oldEnd = previous.length;
    let newEnd = current.length;
    while (oldEnd > start && newEnd > start && previous[oldEnd - 1] === current[newEnd - 1]) {
        oldEnd--;
        newEnd--;
    }
    if (splitsSurrogatePair(previous, oldEnd) || splitsSurrogatePair(current, newEnd)) {
        oldEnd++;
        newEnd++;
    }
    return [{ rangeOffset: start, rangeLength: oldEnd - start, text: current.slice(start, newEnd) }];
}

function splitsSurrogatePair(text, offset) {
    const before = text.charCodeAt(offset - 1);
    const after = text.charCodeAt(offset);
    return before >= 0xd800 && before <= 0xdbff && after >= 0xdc00 && after <= 0xdfff;
}

/** Coalesce keystrokes while the worker is busy; never queue an unbounded chain of old snapshots. */
export class ExampleSynchronizer {
    #example;
    #request;
    #running;
    #disposed = false;

    constructor(example, request) {
        this.#example = example;
        this.#request = request;
        for (const file of example.files) {
            file.remoteVersion = file.version;
            file.remoteText = file.text;
        }
    }

    flush() {
        if (!this.#running) {
            this.#running = this.#flush().finally(() => { this.#running = undefined; });
        }
        return this.#running;
    }

    async #flush() {
        while (!this.#disposed) {
            const file = this.#example.files.find(candidate => candidate.model.getVersionId() !== candidate.remoteVersion);
            if (!file) return;
            let version = file.model.getVersionId();
            let text = file.model.getValue();
            let response = await this.#request({
                method: 'change', uri: file.uri, baseVersion: file.remoteVersion, version,
                changes: minimalChange(file.remoteText, text),
            });
            if (this.#disposed) return;
            if (response.resync) {
                // Recovery sends one full snapshot. Later edits are still coalesced by the loop.
                version = file.model.getVersionId();
                text = file.model.getValue();
                response = await this.#request({ method: 'change', uri: file.uri, baseVersion: response.version, version, text });
            }
            if (this.#disposed) return;
            if (response.stale || response.error || response.version !== version) {
                throw new Error(response.error || 'The editor and language workspace could not synchronize.');
            }
            file.remoteVersion = version;
            file.remoteText = text;
            this.#example.projectVersion = response.projectVersion;
        }
    }

    dispose() { this.#disposed = true; }
}

/** Keep Monaco's models and undo history. Replay their latest contents against a fresh worker's catalog. */
export function reconnectExamples(examples, catalog, request) {
    for (const example of examples) {
        const fresh = catalog.find(item => item.id === example.id);
        if (!fresh || fresh.files.length !== example.files.length || example.files.some(file =>
            !fresh.files.some(item => item.uri === file.uri && item.text === file.text && item.version === file.version))) {
            throw new Error('The example files changed on the server. Copy your edits before reloading this page.');
        }
    }

    for (const example of examples) {
        example.synchronizer.dispose();
        example.epoch++;
        example.projectVersion = catalog.find(item => item.id === example.id).projectVersion;
        for (const file of example.files) file.analysis = undefined;
        example.synchronizer = new ExampleSynchronizer(example, request);
    }
}

export function isCurrentResponse(response, file, expectedVersion, expectedEpoch) {
    return !!response && !response.stale && !file.model.isDisposed() &&
        file.model.getVersionId() === expectedVersion && file.example.epoch === expectedEpoch &&
        response.uri === file.uri && response.version === expectedVersion &&
        response.projectVersion === file.example.projectVersion;
}
