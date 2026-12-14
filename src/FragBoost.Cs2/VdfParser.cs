using System.Text;

namespace FragBoost.Cs2;

/// <summary>
/// Nó de um arquivo VDF/KeyValues da Valve (libraryfolders.vdf, appmanifest_*.acf, localconfig.vdf).
/// Cada chave tem um texto ou um bloco filho. Chaves ignoram maiúsculas e minúsculas.
/// </summary>
public sealed class VdfNode
{
    private readonly List<KeyValuePair<string, object>> _entries = [];

    public IEnumerable<string> Keys => _entries.Select(e => e.Key);

    public IEnumerable<KeyValuePair<string, VdfNode>> Children =>
        _entries.Where(e => e.Value is VdfNode).Select(e => new KeyValuePair<string, VdfNode>(e.Key, (VdfNode)e.Value));

    public string? GetString(string key) =>
        _entries.FirstOrDefault(e => e.Value is string && Same(e.Key, key)).Value as string;

    public VdfNode? GetNode(string key) =>
        _entries.FirstOrDefault(e => e.Value is VdfNode && Same(e.Key, key)).Value as VdfNode;

    public bool ContainsKey(string key) => _entries.Any(e => Same(e.Key, key));

    internal void Add(string key, object value) => _entries.Add(new(key, value));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Leitor do formato texto KeyValues usado pela Steam. Somente leitura.</summary>
public static class VdfParser
{
    public static VdfNode Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var position = 0;
        var root = new VdfNode();
        ParseInto(root, text, ref position, isRoot: true);
        return root;
    }

    public static VdfNode ParseFile(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    private static void ParseInto(VdfNode node, string text, ref int position, bool isRoot)
    {
        while (true)
        {
            var key = NextToken(text, ref position);
            if (key is null)
            {
                if (!isRoot)
                {
                    throw new FormatException("Arquivo VDF terminou antes de fechar um bloco.");
                }

                return;
            }

            if (key == "}")
            {
                if (isRoot)
                {
                    throw new FormatException("'}' sem bloco aberto no arquivo VDF.");
                }

                return;
            }

            var value = NextToken(text, ref position) ?? throw new FormatException($"Chave \"{key}\" sem valor no arquivo VDF.");
            SkipConditional(text, ref position);
            if (value == "{")
            {
                var child = new VdfNode();
                ParseInto(child, text, ref position, isRoot: false);
                node.Add(key, child);
            }
            else
            {
                node.Add(key, value);
            }
        }
    }

    /// <summary>Devolve o próximo texto entre aspas, sem aspas, ou "{" / "}"; <c>null</c> no fim.</summary>
    private static string? NextToken(string text, ref int position)
    {
        SkipWhitespaceAndComments(text, ref position);
        if (position >= text.Length)
        {
            return null;
        }

        var c = text[position];
        if (c is '{' or '}')
        {
            position++;
            return c.ToString();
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
                    sb.Append(text[position] switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        _ => text[position], // \\ e \"
                    });
                }
                else
                {
                    sb.Append(text[position]);
                }

                position++;
            }

            position++; // aspas de fechamento
            return sb.ToString();
        }

        var start = position;
        while (position < text.Length && !char.IsWhiteSpace(text[position]) && text[position] is not ('{' or '}' or '"'))
        {
            position++;
        }

        return text[start..position];
    }

    private static void SkipConditional(string text, ref int position)
    {
        var save = position;
        while (save < text.Length && text[save] is ' ' or '\t')
        {
            save++;
        }

        if (save < text.Length && text[save] == '[')
        {
            var end = text.IndexOf(']', save);
            position = end < 0 ? text.Length : end + 1;
        }
    }

    private static void SkipWhitespaceAndComments(string text, ref int position)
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
                return;
            }
        }
    }
}
