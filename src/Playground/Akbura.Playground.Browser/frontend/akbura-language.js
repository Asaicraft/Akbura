export function registerAkburaLanguages(monaco) {
    const disposables = [];
    for (const [id, extension] of [['akbura', '.akbura'], ['akcss', '.akcss']]) {
        disposables.push(monaco.languages.register({ id, extensions: [extension], aliases: [id === 'akbura' ? 'Akbura' : 'AKCSS'] }));
        disposables.push(monaco.languages.setLanguageConfiguration(id, {
            comments: { lineComment: '//', blockComment: ['/*', '*/'] },
            brackets: [['{', '}'], ['[', ']'], ['(', ')']],
            autoClosingPairs: [
                { open: '{', close: '}', notIn: ['string', 'comment'] },
                { open: '[', close: ']', notIn: ['string', 'comment'] },
                { open: '(', close: ')', notIn: ['string', 'comment'] },
                { open: '"', close: '"', notIn: ['string', 'comment'] },
                { open: "'", close: "'", notIn: ['string', 'comment'] },
            ],
            surroundingPairs: [{ open: '{', close: '}' }, { open: '[', close: ']' }, { open: '(', close: ')' }, { open: '"', close: '"' }],
            indentationRules: {
                increaseIndentPattern: /^.*\{[^}"']*$/,
                decreaseIndentPattern: /^\s*\}/,
            },
            wordPattern: /-?\d*\.?\d\w*|[^\s`~!@#%^&*()=+[\]{}\\|;:'",.<>/?]+/g,
        }));
        // Immediate lexical feedback stays in JavaScript. Workspaces supplies semantic classifications.
        disposables.push(monaco.languages.setMonarchTokensProvider(id, {
            keywords: ['using', 'namespace', 'state', 'hook', 'component', 'if', 'else', 'for', 'foreach', 'in', 'new',
                'var', 'return', 'true', 'false', 'null', 'this', 'global', 'int', 'double', 'float', 'string', 'bool',
                'public', 'private', 'protected', 'internal', 'static', 'readonly', 'async', 'await'],
            tokenizer: {
                root: [
                    [/\/\*/, 'comment', '@comment'],
                    [/\/\/.*$/, 'comment'],
                    [/<!--/, 'comment', '@markupComment'],
                    [/@[\w-]+/, 'keyword'],
                    [/<\/?[A-Za-z_][\w.:]*/, 'type'],
                    [/\$?@?"/, 'string', '@string'],
                    [/'[^'\\]*(?:\\.[^'\\]*)*'/, 'string'],
                    [/\b\d+(?:\.\d+)?[dfm]?\b/i, 'number'],
                    [/[A-Za-z_][\w]*/, { cases: { '@keywords': 'keyword', '@default': 'identifier' } }],
                    [/[{}()[\]]/, '@brackets'],
                    [/[<>+\-*/=!:?^|&%]+/, 'operator'],
                    [/[;,.]/, 'delimiter'],
                ],
                string: [[/[^\\"]+/, 'string'], [/\\./, 'string.escape'], [/"/, 'string', '@pop']],
                comment: [[/[^*]+/, 'comment'], [/\*\//, 'comment', '@pop'], [/\*/, 'comment']],
                markupComment: [[/[^-]+/, 'comment'], [/-->/, 'comment', '@pop'], [/-/, 'comment']],
            },
        }));
    }
    monaco.editor.defineTheme('akbura-dark', {
        base: 'vs-dark', inherit: true,
        rules: [
            { token: 'keyword', foreground: 'C4A5F8' }, { token: 'type', foreground: '6DD6CB' },
            { token: 'string', foreground: 'E5BC87' }, { token: 'number', foreground: 'B8D9A6' },
            { token: 'comment', foreground: '7F94A4' },
        ],
        colors: { 'editor.background': '#121B2C', 'editorLineNumber.foreground': '#64748B',
            'editorLineNumber.activeForeground': '#E2E8F0', 'editor.selectionBackground': '#365175',
            'editor.inactiveSelectionBackground': '#263B57', 'editor.lineHighlightBackground': '#19263B' },
    });
    return disposables;
}
