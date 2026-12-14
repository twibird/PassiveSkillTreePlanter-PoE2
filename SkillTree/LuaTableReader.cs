using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace PassiveSkillTreePlanter.SkillTree;

/// <summary>
/// Reads the data-only Lua that Path of Building writes for its tree data (src/TreeData/&lt;version&gt;/tree.lua:
/// "return { key=value, [1]=value, ... }") into the same shape as PoB's tree.json.
/// From 1_0 on PoB2 only ships tree.lua, so this is what makes newer trees importable.
/// </summary>
public static class LuaTableReader
{
    public static bool LooksLikeLua(string text)
    {
        return text.AsSpan().TrimStart().StartsWith("return", StringComparison.Ordinal);
    }

    public static JToken Parse(string text)
    {
        var parser = new Parser(text);
        parser.SkipTrivia();
        if (parser.TryConsumeWord("return"))
        {
            parser.SkipTrivia();
        }

        var value = parser.ReadValue();
        parser.SkipTrivia();
        if (!parser.AtEnd)
        {
            throw parser.Error("Unexpected trailing content");
        }

        return value;
    }

    private sealed class Parser(string text)
    {
        private int _pos;

        public bool AtEnd => _pos >= text.Length;

        public FormatException Error(string message)
        {
            var line = 1 + text.AsSpan(0, Math.Min(_pos, text.Length)).Count('\n');
            return new FormatException($"{message} at line {line} of tree.lua");
        }

        public void SkipTrivia()
        {
            while (_pos < text.Length)
            {
                if (char.IsWhiteSpace(text[_pos]))
                {
                    _pos++;
                }
                else if (string.CompareOrdinal(text, _pos, "--", 0, 2) == 0)
                {
                    var end = text.IndexOf('\n', _pos);
                    _pos = end < 0 ? text.Length : end + 1;
                }
                else
                {
                    return;
                }
            }
        }

        public bool TryConsumeWord(string word)
        {
            if (string.CompareOrdinal(text, _pos, word, 0, word.Length) != 0 ||
                (_pos + word.Length < text.Length && IsIdentifierChar(text[_pos + word.Length])))
            {
                return false;
            }

            _pos += word.Length;
            return true;
        }

        private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        private char Peek => _pos < text.Length ? text[_pos] : '\0';

        private void Expect(char c)
        {
            SkipTrivia();
            if (Peek != c)
            {
                throw Error($"Expected '{c}'");
            }

            _pos++;
        }

        public JToken ReadValue()
        {
            SkipTrivia();
            var c = Peek;
            if (c == '{')
            {
                return ReadTable();
            }

            if (c is '"' or '\'')
            {
                return new JValue(ReadString());
            }

            if (c == '-' || c == '.' || char.IsDigit(c))
            {
                return ReadNumber();
            }

            if (TryConsumeWord("true"))
            {
                return new JValue(true);
            }

            if (TryConsumeWord("false"))
            {
                return new JValue(false);
            }

            if (TryConsumeWord("nil"))
            {
                return JValue.CreateNull();
            }

            throw Error($"Unexpected '{c}'");
        }

        private JToken ReadTable()
        {
            Expect('{');
            var entries = new List<(object Key, JToken Value)>();
            var nextIndex = 1L;
            while (true)
            {
                SkipTrivia();
                if (Peek == '}')
                {
                    _pos++;
                    break;
                }

                object key;
                if (Peek == '[')
                {
                    _pos++;
                    var keyToken = ReadValue();
                    Expect(']');
                    Expect('=');
                    key = keyToken.Type switch
                    {
                        JTokenType.Integer => keyToken.Value<long>(),
                        JTokenType.String => keyToken.Value<string>(),
                        _ => keyToken.ToString(),
                    };
                }
                else if (char.IsLetter(Peek) || Peek == '_')
                {
                    var start = _pos;
                    while (_pos < text.Length && IsIdentifierChar(text[_pos]))
                    {
                        _pos++;
                    }

                    var word = text[start.._pos];
                    SkipTrivia();
                    if (Peek == '=')
                    {
                        _pos++;
                        key = word;
                    }
                    else
                    {
                        // positional true/false/nil
                        _pos = start;
                        key = nextIndex++;
                    }
                }
                else
                {
                    key = nextIndex++;
                }

                var value = ReadValue();
                if (value.Type != JTokenType.Null)
                {
                    entries.Add((key, value));
                }

                SkipTrivia();
                if (Peek is ',' or ';')
                {
                    _pos++;
                }
                else if (Peek != '}')
                {
                    throw Error("Expected ',' or '}'");
                }
            }

            return ToToken(entries);
        }

        /// <summary>
        /// Tables keyed 1..n become arrays (PoB's tree.json writes "groups" this way, with null for gaps);
        /// everything else becomes an object, like "nodes" keyed by skill id.
        /// </summary>
        private static JToken ToToken(List<(object Key, JToken Value)> entries)
        {
            if (entries.Count == 0)
            {
                return new JArray();
            }

            if (entries.All(e => e.Key is long and >= 1))
            {
                var max = entries.Max(e => (long)e.Key);
                if (max <= entries.Count * 1.5 + 1)
                {
                    var array = new JToken[max];
                    foreach (var (key, value) in entries)
                    {
                        array[(long)key - 1] = value;
                    }

                    return new JArray(array.Select(v => v ?? JValue.CreateNull()));
                }
            }

            var obj = new JObject();
            foreach (var (key, value) in entries)
            {
                obj[Convert.ToString(key, CultureInfo.InvariantCulture)!] = value;
            }

            return obj;
        }

        private string ReadString()
        {
            var quote = text[_pos++];
            var sb = new StringBuilder();
            while (true)
            {
                if (_pos >= text.Length)
                {
                    throw Error("Unterminated string");
                }

                var c = text[_pos++];
                if (c == quote)
                {
                    return sb.ToString();
                }

                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (_pos >= text.Length)
                {
                    throw Error("Unterminated string");
                }

                var e = text[_pos++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '\n': sb.Append('\n'); break;
                    case >= '0' and <= '9':
                    {
                        // \ddd is a byte; PoB only uses it for ASCII
                        var code = e - '0';
                        for (var i = 0; i < 2 && char.IsDigit(Peek); i++)
                        {
                            code = code * 10 + (text[_pos++] - '0');
                        }

                        sb.Append((char)code);
                        break;
                    }
                    default: sb.Append(e); break;
                }
            }
        }

        private JToken ReadNumber()
        {
            var start = _pos;
            if (Peek == '-')
            {
                _pos++;
            }

            while (_pos < text.Length && (char.IsDigit(text[_pos]) || text[_pos] is '.' or 'e' or 'E' ||
                                          (text[_pos] is '+' or '-' && text[_pos - 1] is 'e' or 'E')))
            {
                _pos++;
            }

            var s = text[start.._pos];
            if (long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
            {
                return new JValue(l);
            }

            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            {
                return new JValue(d);
            }

            throw Error($"Bad number '{s}'");
        }
    }
}
