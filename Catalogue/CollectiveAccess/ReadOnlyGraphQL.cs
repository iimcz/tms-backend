using System.Text.RegularExpressions;

namespace tms_backend.Catalogue.CollectiveAccess;

/// <summary>
/// Validates that a GraphQL query is a single read-only document: no mutations/subscriptions,
/// no introspection fields, no <c>jwt</c> argument (TMS supplies auth), with size/nesting limits.
/// Also returns the parsed selection tree for citation extraction.
/// </summary>
internal sealed partial class ReadOnlyGraphQL(string query)
{
    public const int MaxQueryLength = 16_384;
    private const int MaxNesting = 32;
    private const string InvalidDocument = "Supply one valid GraphQL query. Mutations and subscriptions are unavailable.";

    private int _offset;
    private string _token = "";

    public static string? Validate(string query, out GraphQLSelections? selections)
    {
        selections = null;
        if (query.Length > MaxQueryLength)
            return "The GraphQL query exceeds the size limit.";

        try
        {
            selections = new ReadOnlyGraphQL(query).ReadDocument();
            return null;
        }
        catch (FormatException error)
        {
            return error.Message;
        }
        catch (RegexMatchTimeoutException)
        {
            return InvalidDocument;
        }
    }

    private GraphQLSelections ReadDocument()
    {
        Advance();
        List<GraphQLSelection>? selections = null;
        var fragments = new Dictionary<string, List<GraphQLSelection>>();
        while (_token.Length > 0)
        {
            if (Take("fragment"))
            {
                var name = ReadName();
                Require(name != "on");
                Expect("on");
                ReadName();
                ReadDirectives(0);
                Require(fragments.TryAdd(name, ReadSelections(0)));
                continue;
            }

            Require(selections == null);
            if (Take("query"))
            {
                if (IsName) ReadName();
                if (Take("("))
                {
                    do
                    {
                        Expect("$");
                        ReadName();
                        Expect(":");
                        ReadType(0);
                        if (Take("=")) ReadValue(0, allowVariable: false);
                        ReadDirectives(0, allowVariable: false);
                    } while (!Take(")"));
                }
                ReadDirectives(0);
            }
            selections = ReadSelections(0);
        }
        return new(selections ?? throw new FormatException(InvalidDocument), fragments);
    }

    private List<GraphQLSelection> ReadSelections(int depth)
    {
        Require(depth < MaxNesting);
        Expect("{");
        var selections = new List<GraphQLSelection>();
        do
        {
            if (Take("..."))
            {
                if (Take("on")) ReadName();
                else if (IsName)
                {
                    selections.Add(new(ReadName(), null, []));
                    ReadDirectives(depth);
                    continue;
                }
                ReadDirectives(depth);
                selections.AddRange(ReadSelections(depth + 1));
                continue;
            }

            var key = ReadName();
            var name = Take(":") ? ReadName() : key;
            if (name is "__schema" or "__type")
                throw new FormatException("Use collectiveaccess_get_schema for schema introspection.");
            if (name is "login" or "refresh" or "configurationFile")
                throw new FormatException("This CollectiveAccess field is unavailable.");
            ReadArguments(depth, allowVariable: true);
            ReadDirectives(depth);
            selections.Add(new(name, key, _token == "{" ? ReadSelections(depth + 1) : []));
        } while (!Take("}"));
        return selections;
    }

    private void ReadDirectives(int depth, bool allowVariable = true)
    {
        while (Take("@"))
        {
            ReadName();
            ReadArguments(depth, allowVariable);
        }
    }

    private void ReadArguments(int depth, bool allowVariable)
    {
        if (!Take("(")) return;
        do
        {
            if (ReadName() == "jwt")
                throw new FormatException("TMS supplies CollectiveAccess authentication. Omit the jwt argument.");
            Expect(":");
            ReadValue(depth, allowVariable);
        } while (!Take(")"));
    }

    private void ReadType(int depth)
    {
        Require(depth < MaxNesting);
        if (Take("["))
        {
            ReadType(depth + 1);
            Expect("]");
        }
        else ReadName();
        Take("!");
    }

    private void ReadValue(int depth, bool allowVariable)
    {
        Require(depth < MaxNesting);
        if (Take("["))
        {
            while (!Take("]")) ReadValue(depth + 1, allowVariable);
        }
        else if (Take("{"))
        {
            while (!Take("}"))
            {
                ReadName();
                Expect(":");
                ReadValue(depth + 1, allowVariable);
            }
        }
        else if (allowVariable && Take("$")) ReadName();
        else
        {
            Require(IsName || _token.Length > 0 && (_token[0] is '"' or '-' || char.IsAsciiDigit(_token[0])));
            Advance();
        }
    }

    private bool IsName => _token.Length > 0 && (char.IsAsciiLetter(_token[0]) || _token[0] == '_');

    private string ReadName()
    {
        Require(IsName);
        var name = _token;
        Advance();
        return name;
    }

    private void Expect(string token) => Require(Take(token));

    private bool Take(string token)
    {
        if (_token != token) return false;
        Advance();
        return true;
    }

    private void Advance()
    {
        while (_offset < query.Length)
        {
            var match = Lexeme().Match(query, _offset);
            Require(match.Success);
            _offset += match.Length;
            if (match.Groups["ignored"].Success) continue;
            _token = match.Value;
            return;
        }
        _token = "";
    }

    private static void Require(bool condition)
    {
        if (!condition) throw new FormatException(InvalidDocument);
    }

    // Match whole comments and strings before interpreting any GraphQL keywords or punctuation.
    [GeneratedRegex(""""
        \G(?:
            (?<ignored>[\uFEFF,\t\r\n ]+|\#[^\r\n]*)
            |"""(?:\\"""|(?!\\"""|""")[\s\S])*"""
            |(?!""")"(?:[^"\\\x00-\x1F]|\\(?:["\\/bfnrt]|u(?:[0-9A-Fa-f]{4}|\{[0-9A-Fa-f]{1,6}\})))*"
            |[_A-Za-z][_0-9A-Za-z]*
            |-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?(?![._A-Za-z0-9])
            |\.\.\.|[!$():=@\[\]{}]
        )
        """", RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Lexeme();
}

internal sealed record GraphQLSelections(List<GraphQLSelection> Query,
    Dictionary<string, List<GraphQLSelection>> Fragments);

internal sealed record GraphQLSelection(string Name, string? ResponseKey, List<GraphQLSelection> Children);
