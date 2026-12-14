using System.Text;

namespace FragBoost.Cs2;

/// <summary>
/// Edita um único valor de um arquivo VDF trocando só aquele trecho do texto: o resto do arquivo
/// (formatação, ordem, outros apps) continua byte a byte igual. Usado no localconfig.vdf da Steam.
/// </summary>
public static class VdfTextEditor
{
    /// <summary>Valor de <paramref name="key"/> dentro do bloco <paramref name="path"/>; <c>null</c> se não existir.</summary>
    public static string? GetValue(string text, IReadOnlyList<string> path, string key)
    {
        var node = Navigate(Parse(text), path);
        return node?.FindValue(key)?.Value.Value;
    }

    /// <summary>
    /// Grava (ou, com <paramref name="value"/> = <c>null</c>, remove) um valor. Cria os blocos que
    /// faltarem a partir do primeiro bloco existente do caminho.
    /// </summary>
    public static string SetValue(string text, IReadOnlyList<string> path, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count == 0)
        {
            throw new ArgumentException("O caminho precisa ter pelo menos um bloco.", nameof(path));
        }

        var root = Parse(text);
        var node = root;
        var depth = 0;
        foreach (var name in path)
        {
            var child = node.FindChild(name);
            if (child is null)
            {
                break;
            }

            node = child;
            depth++;
        }

        if (depth == path.Count)
        {
            var existing = node.FindValue(key);
            if (existing is { } entry)
            {
                if (value is null)
                {
                    return RemoveEntry(text, entry.Key.Start, entry.Value.End);
                }

                return text[entry.Value.Start] == '"'
                    ? text[..(entry.Value.Start + 1)] + Escape(value) + text[(entry.Value.End - 1)..]
                    : text[..entry.Value.Start] + '"' + Escape(value) + '"' + text[entry.Value.End..];
            }

            return value is null ? text : InsertAfterBrace(text, node, Line(key, value, Indent(text, node) + "\t"));
        }

        if (value is null)
        {
            return text; // nada para remover
        }

        if (depth == 0)
        {
            throw new FormatException($"O bloco \"{path[0]}\" não existe no arquivo.");
        }

        // Cria os blocos que faltam dentro do último bloco encontrado.
        var indent = Indent(text, node) + "\t";
        var sb = new StringBuilder();
        var opened = new List<string>();
        for (var i = depth; i < path.Count; i++)
        {
            sb.Append('\n').Append(indent).Append('"').Append(Escape(path[i])).Append("\"\n").Append(indent).Append('{');
            opened.Add(indent);
            indent += "\t";
        }

        sb.Append(Line(key, value, indent));
        for (var i = opened.Count - 1; i >= 0; i--)
        {
            sb.Append('\n').Append(opened[i]).Append('}');
        }

        return InsertAfterBrace(text, node, sb.ToString());
    }

    /// <summary>Arquivos com condições "[$WIN32]" não são editados: o leitor as ignora e poderia perder a informação.</summary>
    public static bool HasConditionals(string text) => text.Contains("[$", StringComparison.Ordinal);

    public static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string Line(string key, string value, string indent) =>
        $"\n{indent}\"{Escape(key)}\"\t\t\"{Escape(value)}\"";

    private static string InsertAfterBrace(string text, Node node, string insertion) =>
        text[..(node.OpenBrace + 1)] + insertion + text[(node.OpenBrace + 1)..];

    /// <summary>Recuo da linha onde o bloco abre (as chaves internas ficam um tab à frente).</summary>
    private static string Indent(string text, Node node)
    {
        if (node.OpenBrace < 0)
        {
            return string.Empty;
        }

        var lineStart = text.LastIndexOf('\n', node.OpenBrace) + 1;
        var end = lineStart;
        while (end < text.Length && text[end] is '\t' or ' ')
        {
            end++;
        }

        return text[lineStart..end];
    }

    private static string RemoveEntry(string text, int start, int end)
    {
        var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1));
        var onlyWhitespaceBefore = lineStart >= 0 && text.AsSpan(lineStart + 1, start - lineStart - 1).Trim().IsEmpty;
        return onlyWhitespaceBefore ? text[..lineStart] + text[end..] : text[..start] + text[end..];
    }

    private static Node? Navigate(Node root, IReadOnlyList<string> path)
    {
        var node = root;
        foreach (var name in path)
        {
            node = node.FindChild(name);
            if (node is null)
            {
                return null;
            }
        }

        return node;
    }

    private readonly record struct Token(string Value, int Start, int End);

    private sealed class Node(int openBrace)
    {
        public int OpenBrace { get; } = openBrace;

        public List<(Token Key, Token? Value, Node? Child)> Entries { get; } = [];

        public Node? FindChild(string name) =>
            Entries.LastOrDefault(e => e.Child is not null && Same(e.Key.Value, name)).Child;

        public (Token Key, Token Value)? FindValue(string key)
        {
            foreach (var entry in Entries)
            {
                if (entry.Value is { } value && Same(entry.Key.Value, key))
                {
                    return (entry.Key, value);
                }
            }

            return null;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private static Node Parse(string text)
    {
        var position = 0;
        var root = new Node(-1);
        ParseInto(root, text, ref position, isRoot: true);
        return root;
    }

    private static void ParseInto(Node node, string text, ref int position, bool isRoot)
    {
        while (true)
        {
            var key = Next(text, ref position);
            if (key is null)
            {
                if (!isRoot)
                {
                    throw new FormatException("Arquivo VDF terminou antes de fechar um bloco.");
                }

                return;
            }

            if (key.Value.Value == "}" && key.Value.End - key.Value.Start == 1 && text[key.Value.Start] == '}')
            {
                if (isRoot)
                {
                    throw new FormatException("'}' sem bloco aberto no arquivo VDF.");
                }

                return;
            }

            var value = Next(text, ref position) ?? throw new FormatException($"Chave \"{key.Value.Value}\" sem valor.");
            if (value.Value == "{" && text[value.Start] == '{')
            {
                var child = new Node(value.Start);
                ParseInto(child, text, ref position, isRoot: false);
                node.Entries.Add((key.Value, null, child));
            }
            else
            {
                node.Entries.Add((key.Value, value, null));
            }
        }
    }

    private static Token? Next(string text, ref int position)
    {
        while (position < text.Length)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                position++;
            }
            else if (text[position] == '/' && position + 1 < text.Length && text[position + 1] == '/')
            {
                while (position < text.Length && text[position] != '\n')
                {
                    position++;
                }
            }
            else
            {
                break;
            }
        }

        if (position >= text.Length)
        {
            return null;
        }

        var start = position;
        var c = text[position];
        if (c is '{' or '}')
        {
            position++;
            return new Token(c.ToString(), start, position);
        }

        if (c == '"')
        {
            position++;
            var sb = new StringBuilder();
            while (position < text.Length && text[position] != '"')
            {
                if (text[position] == '\\' && position + 1 < text.Length)
                {
                    position++;
                    sb.Append(text[position] switch { 'n' => '\n', 't' => '\t', _ => text[position] });
                }
                else
                {
                    sb.Append(text[position]);
                }

                position++;
            }

            position++;
            return new Token(sb.ToString(), start, position);
        }

        while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"'))
        {
            position++;
        }

        return new Token(text[start..position], start, position);
    }
}

/// <summary>Grava arquivos de forma segura: escreve num temporário e troca de uma vez.</summary>
public static class AtomicFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string? ReadOrNull(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

    public static void WriteAllText(string path, string content)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temp = path + ".fragboost.tmp";
        File.WriteAllText(temp, content, Utf8NoBom);
        File.Move(temp, path, overwrite: true);
    }
}
