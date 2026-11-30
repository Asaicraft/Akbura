export function abortError(message = 'The request was superseded.') {
    return new DOMException(message, 'AbortError');
}

/** A request owns its cancellation subscription, timeout and pending-map entry. */
export class WorkspaceClient {
    #worker;
    #pending = new Map();
    #nextId = 0;
    #failure;

    constructor(worker) {
        this.#worker = worker;
        worker.addEventListener('message', event => this.#receive(event.data));
        worker.addEventListener('error', event => this.#fail(new Error(event.message || 'The language worker stopped.')));
        worker.addEventListener('messageerror', () => this.#fail(new Error('The language worker returned an unreadable message.')));
    }

    request(payload, { signal, timeout = 60_000 } = {}) {
        if (this.#failure) return Promise.reject(this.#failure);
        if (signal?.aborted) return Promise.reject(abortError());

        const id = ++this.#nextId;
        return new Promise((resolve, reject) => {
            const cancel = () => {
                if (!this.#pending.has(id)) return;
                this.#worker.postMessage({ type: 'cancel', id });
                this.#finish(id, undefined, abortError());
            };
            const timer = setTimeout(() => {
                this.#worker.postMessage({ type: 'cancel', id });
                this.#finish(id, undefined, new Error(`The ${payload.method} request timed out.`));
            }, timeout);
            this.#pending.set(id, {
                resolve, reject,
                cleanup: () => {
                    clearTimeout(timer);
                    signal?.removeEventListener('abort', cancel);
                },
            });
            signal?.addEventListener('abort', cancel, { once: true });
            try {
                this.#worker.postMessage({ type: 'request', id, payload });
            } catch (error) {
                this.#finish(id, undefined, error);
            }
        });
    }

    #receive(message) {
        if (message.type === 'fatal') {
            this.#fail(new Error(message.error));
        } else if (message.type === 'response') {
            const error = message.cancelled ? abortError() : message.error ? new Error(message.error) : undefined;
            this.#finish(message.id, message.result, error);
        }
    }

    #finish(id, result, error) {
        const pending = this.#pending.get(id);
        if (!pending) return;
        this.#pending.delete(id);
        pending.cleanup();
        if (error) pending.reject(error);
        else pending.resolve(result);
    }

    #fail(error) {
        this.#failure = error;
        for (const id of this.#pending.keys()) this.#finish(id, undefined, error);
    }

    dispose() {
        this.#fail(abortError('The playground was closed.'));
        this.#worker.terminate();
    }
}
