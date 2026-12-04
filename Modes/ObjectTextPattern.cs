using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Configurator;

internal sealed class ObjectTextPattern
{
    internal const int MaxLength = 128;
    internal const string SearchHint = "Маска на всё значение: * — любое число символов, ? — один символ. ~* и ~? ищут сами знаки.";

    private readonly Regex _pattern;
    private readonly bool _hasWildcards;

    internal ObjectTextPattern(string text, bool ignoreCase = false, bool prefix = false)
    {
        var expression = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char symbol = text[i];
            if (symbol == '~' && i + 1 < text.Length && text[i + 1] is '*' or '?' or '~')
            {
                expression.Append(Regex.Escape(text[++i].ToString()));
            }
            else if (symbol is '*' or '?')
            {
                _hasWildcards = true;
                expression.Append(symbol == '*' ? "(.*)" : "(.)");
            }
            else
            {
                expression.Append(Regex.Escape(symbol.ToString()));
            }
        }

        string regex = prefix ? @"\A" + expression : _hasWildcards ? @"\A" + expression + @"\z" : expression.ToString();
        var options = RegexOptions.NonBacktracking | RegexOptions.Singleline | RegexOptions.CultureInvariant;
        if (ignoreCase) options |= RegexOptions.IgnoreCase;
        _pattern = new Regex(regex, options);
    }

    internal bool IsMatch(string value) => _pattern.IsMatch(value);

    internal string Replace(string value, string replacement) => _hasWildcards
        ? _pattern.Replace(value, replacement)
        : _pattern.Replace(value, _ => replacement);
}
