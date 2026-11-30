const priority = { initialize: 0, change: 0, complete: 1, resolveCompletion: 1, hover: 2, diagnostics: 3, classify: 3, analyze: 3, compile: 4 };
const replaceable = new Set(['complete', 'hover', 'diagnostics', 'classify', 'analyze', 'compile']);

/** No two dispatches may mutate the same .NET workspace concurrently. */
export class RequestQueue {
    #dispatch;
    #respond;
    #schedule;
    #queue = [];
    #active;
    #scheduled = false;

    constructor(dispatch, respond, schedule = callback => setTimeout(callback, 0)) {
        this.#dispatch = dispatch;
        this.#respond = respond;
        this.#schedule = schedule;
    }

    enqueue(message) {
        const { id, payload } = message;
        if (replaceable.has(payload.method)) {
            const scope = payload.uri ?? payload.exampleId;
            for (const queued of this.#queue) {
                if (!queued.cancelled && queued.payload.method === payload.method &&
                    (queued.payload.uri ?? queued.payload.exampleId) === scope) {
                    queued.cancelled = true;
                    this.#respond({ type: 'response', id: queued.id, cancelled: true });
                }
            }
        }
        this.#queue.push({ id, payload, cancelled: false });
        this.#wake();
    }

    cancel(id) {
        const request = this.#active?.id === id ? this.#active : this.#queue.find(item => item.id === id);
        if (request) request.cancelled = true;
    }

    #wake() {
        if (this.#active || this.#scheduled) return;
        this.#scheduled = true;
        this.#schedule(() => {
            this.#scheduled = false;
            void this.#runOne();
        });
    }

    async #runOne() {
        this.#queue = this.#queue.filter(item => !item.cancelled);
        this.#queue.sort((left, right) => (priority[left.payload.method] ?? 3) - (priority[right.payload.method] ?? 3));
        const request = this.#queue.shift();
        if (!request) return;
        this.#active = request;
        try {
            const result = await this.#dispatch(request.payload);
            if (!request.cancelled) this.#respond({ type: 'response', id: request.id, result });
        } catch (error) {
            if (!request.cancelled) this.#respond({ type: 'response', id: request.id,
                error: error?.message ?? String(error), stack: error?.stack });
        } finally {
            this.#active = undefined;
            // A macrotask yield lets queued edits/cancellation arrive before another CPU-bound call.
            if (this.#queue.length) this.#wake();
        }
    }
}
