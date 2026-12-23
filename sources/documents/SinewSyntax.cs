namespace SinewPlugins.Documents;

/// <summary>Sinew's syntax for Typst's highlighter (a Sublime Text syntax), after the grammar in editors/ of the Sinew repository.</summary>
public static class SinewSyntax
{
    public const string FileName = "sinew.sublime-syntax";

    public const string Text = """
        %YAML 1.2
        ---
        name: Sinew
        file_extensions: [snw, sinew]
        scope: source.sinew
        contexts:
          main:
            - match: '#.*$'
              scope: comment.line.number-sign.sinew
            - match: '"'
              scope: punctuation.definition.string.begin.sinew
              push: string
            - match: '@\d{4}-\d{2}-\d{2}(T\d{2}:\d{2}(:\d{2}(\.\d+)?)?)?'
              scope: constant.other.date.sinew
            - match: '\b\d[\d_]*(\.\d[\d_]*)?([eE][+-]?\d+)?\b'
              scope: constant.numeric.sinew
            - match: '\b(fn)\s+([\p{L}_][\p{L}\p{N}_]*)'
              captures:
                1: keyword.declaration.function.sinew
                2: entity.name.function.sinew
            - match: '\b(unit)\s+([\p{L}_][\p{L}\p{N}_]*)'
              captures:
                1: keyword.declaration.unit.sinew
                2: entity.name.type.unit.sinew
            - match: '^\s*(type)\s+([\p{L}_][\p{L}\p{N}_]*)\s*(?==)'
              captures:
                1: keyword.declaration.type.sinew
                2: entity.name.type.sinew
            - match: '\b(true|false|missing)\b'
              scope: constant.language.sinew
            - match: '\b(and|or|not|in|is)\b'
              scope: keyword.operator.word.sinew
            - match: '\b(if|else|do|end|fn|as|by|where|use|args|unit|show|report|section|text|expect|warn|watch|live|with|read|save|case|when)\b(?!\s*:)'
              scope: keyword.control.sinew
            - match: '(?<=\|)\s*(group\s+by|count\s+by|[\p{L}_][\p{L}\p{N}_]*)'
              captures:
                1: support.function.verb.sinew
            - match: '\b([\p{L}_][\p{L}\p{N}_]*)\s*(?=\()'
              captures:
                1: entity.name.function.call.sinew
            - match: '\||=>|==|!=|<=|>=|<|>|=|±|[-+*/%?$]'
              scope: keyword.operator.sinew
            - match: '\{'
              push: braces
            - match: '[\p{L}_][\p{L}\p{N}_]*'
              scope: variable.other.sinew
          braces:
            - match: '\}'
              pop: true
            - include: main
          string:
            - meta_scope: string.quoted.double.sinew
            - match: '\\.'
              scope: constant.character.escape.sinew
            - match: '\{'
              scope: punctuation.section.interpolation.begin.sinew
              push: interpolation
            - match: '"|$'
              scope: punctuation.definition.string.end.sinew
              pop: true
          interpolation:
            - meta_scope: meta.interpolation.sinew
            - clear_scopes: 1
            - match: '\}'
              scope: punctuation.section.interpolation.end.sinew
              pop: true
            - include: main
        """;
}
