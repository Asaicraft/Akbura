export function rangeFromOffsets(model, start, length) {
    const first = model.getPositionAt(start);
    const last = model.getPositionAt(start + length);
    return { startLineNumber: first.lineNumber, startColumn: first.column, endLineNumber: last.lineNumber, endColumn: last.column };
}

export function completionSnippet(text, caretOffsetFromEnd = 0) {
    const caret = Math.max(0, Math.min(text.length, text.length - caretOffsetFromEnd));
    const escape = value => value.replace(/[\\$}]/g, '\\$&');
    return escape(text.slice(0, caret)) + '$0' + escape(text.slice(caret));
}

export const semanticTokenTypes = [
    'namespace', 'type', 'class', 'struct', 'interface', 'enum', 'typeParameter',
    'parameter', 'variable', 'property', 'enumMember', 'event', 'function', 'method',
    'keyword', 'comment', 'string', 'number', 'operator', 'decorator',
];

const classificationTypes = {
    Keyword: 'keyword', Namespace: 'namespace', Type: 'type', Component: 'class',
    Attribute: 'property', Identifier: 'variable', Directive: 'keyword', String: 'string',
    Number: 'number', Comment: 'comment', Operator: 'operator', Utility: 'decorator',
    UtilityModifier: 'decorator', MarkupExtensionType: 'class', MarkupExtensionProperty: 'property',
    MarkupExtensionValue: 'variable', ClassName: 'class', StructName: 'struct',
    InterfaceName: 'interface', EnumName: 'enum', DelegateName: 'type', TypeParameterName: 'typeParameter',
    MethodName: 'method', ExtensionMethodName: 'method', PropertyName: 'property', EventName: 'event',
    FieldName: 'variable', EnumMemberName: 'enumMember', ConstantName: 'variable', LocalName: 'variable',
    ParameterName: 'parameter', LabelName: 'variable',
};

/** Monaco's semantic-token stream uses sorted, single-line, non-overlapping spans. */
export function encodeSemanticTokens(model, classifiedSpans) {
    const tokens = [];
    for (const span of classifiedSpans) {
        const type = semanticTokenTypes.indexOf(classificationTypes[span.kind]);
        if (type < 0 || span.length <= 0 || span.start < 0) continue;
        const endOffset = Math.min(model.getValueLength(), span.start + span.length);
        let offset = span.start;
        while (offset < endOffset) {
            const start = model.getPositionAt(offset);
            const lineEnd = model.getOffsetAt({ lineNumber: start.lineNumber, column: model.getLineMaxColumn(start.lineNumber) });
            const length = Math.min(endOffset, lineEnd) - offset;
            if (length > 0) tokens.push({ line: start.lineNumber - 1, column: start.column - 1, length, type });
            if (lineEnd >= endOffset || start.lineNumber === model.getLineCount()) break;
            offset = model.getOffsetAt({ lineNumber: start.lineNumber + 1, column: 1 });
        }
    }
    tokens.sort((left, right) => left.line - right.line || left.column - right.column || left.length - right.length);
    const encoded = [];
    let previousLine = 0;
    let previousColumn = 0;
    let previousEnd = -1;
    for (const token of tokens) {
        if (token.line === previousLine && token.column < previousEnd) continue;
        encoded.push(token.line - previousLine, token.line === previousLine ? token.column - previousColumn : token.column,
            token.length, token.type, 0);
        previousLine = token.line;
        previousColumn = token.column;
        previousEnd = token.column + token.length;
    }
    return new Uint32Array(encoded);
}
