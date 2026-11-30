/** Monaco and Roslyn offsets both count UTF-16 code units, including CR/LF and surrogate pairs. */
export function minimalChange(previous, current) {
    let start = 0;
    while (start < previous.length && start < current.length && previous[start] === current[start]) start++;
    if (start === previous.length && start === current.length) return [];
    let oldEnd = previous.length;
    let newEnd = current.length;
    while (oldEnd > start && newEnd > start && previous[oldEnd - 1] === current[newEnd - 1]) {
        oldEnd--;
        newEnd--;
    }
    return [{ rangeOffset: start, rangeLength: oldEnd - start, text: current.slice(start, newEnd) }];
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
            if (response.resync) {
                // Recovery sends one full snapshot. Later edits are still coalesced by the loop.
                version = file.model.getVersionId();
                text = file.model.getValue();
                response = await this.#request({ method: 'change', uri: file.uri, baseVersion: response.version, version, text });
            }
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

export function isCurrentResponse(response, file, expectedVersion, expectedEpoch) {
    return !!response && !response.stale && !file.model.isDisposed() &&
        file.model.getVersionId() === expectedVersion && file.example.epoch === expectedEpoch &&
        response.uri === file.uri && response.version === expectedVersion &&
        response.projectVersion === file.example.projectVersion;
}
