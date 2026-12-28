using System;
using System.Collections.Generic;
using System.Text;
using System.Web;

namespace Calcpad.Core
{
    internal sealed partial class HtmlInserts
    {
        // Follows the HTML tokenizer far enough to know tags, attributes, and scripts
        private sealed class Writer(int capacity, Func<InsertedValue, string, string> expandImage,
            Func<InsertedValue, string> onTagName)
        {
            private enum State
            {
                Data, TagOpen, TagName, BeforeName, Name, AfterName, BeforeValue, Quoted, Unquoted,
                Declaration, Comment, Bogus, RawText
            }

            private readonly StringBuilder _out = new(capacity);
            private readonly StringBuilder _tag = new();
            private readonly StringBuilder _name = new();
            private readonly StringBuilder _pending = new();
            // Shown once the tag being written has closed
            private readonly StringBuilder _errors = new();
            private State _state;
            private char _quote;
            private bool _isQuoted;
            private bool _isEndTag;
            private int _foreign;
            private int _valueStart;
            // The string that put text into the current attribute
            private InsertedValue _source;

            private bool IsOutsideTags => _state is State.Data or State.RawText or State.Comment;

            public override string ToString() => _out.ToString();

            internal void Insert(InsertedValue value)
            {
                var text = value.Value;
                if (_state is State.TagOpen or State.TagName)
                {
                    // Letters too, so no string can name an element
                    if (!_isEndTag && (_state == State.TagName || text.Length > 0 && (char.IsAsciiLetter(text[0]) || text[0] == '/')))
                        _errors.Append(onTagName(value));

                    text = EncodeAll(text, false);
                }
                else if (value.Kind == InsertKind.Text || !IsOutsideTags)
                    text = IsOutsideTags || _state == State.Quoted ? HttpUtility.HtmlEncode(text) : EncodeAll(text, true);

                foreach (var c in text)
                    Write(c, value);
            }

            internal void FlushErrors()
            {
                _out.Append(_errors);
                _errors.Clear();
            }

            internal void Write(char c, InsertedValue source)
            {
                var isSpace = c is ' ' or '\t' or '\n' or '\f' or '\r';
                switch (_state)
                {
                    case State.Data:
                        if (c == '>' && _errors.Length > 0)
                        {
                            _out.Append(c);
                            FlushErrors();
                            return;
                        }
                        if (c == '<')
                            _state = State.TagOpen;
                        break;
                    case State.TagOpen:
                        if (char.IsAsciiLetter(c))
                        {
                            _tag.Clear().Append(char.ToLowerInvariant(c));
                            _state = State.TagName;
                        }
                        else if (c == '/' && !_isEndTag)
                            _isEndTag = true;
                        else if (c == '!' && !_isEndTag)
                        {
                            _name.Clear();
                            _state = State.Declaration;
                        }
                        else if (c == '?' || _isEndTag && c != '>')
                            _state = State.Bogus;
                        else
                        {
                            _isEndTag = false;
                            _state = c == '<' ? State.TagOpen : State.Data;
                        }
                        break;
                    case State.TagName:
                        if (isSpace || c == '/')
                            _state = State.BeforeName;
                        else if (c == '>')
                        {
                            CloseTag(c, false);
                            return;
                        }
                        else
                            _tag.Append(char.ToLowerInvariant(c));
                        break;
                    case State.BeforeName:
                        if (c == '>')
                        {
                            CloseTag(c, _out.Length > 0 && _out[^1] == '/');
                            return;
                        }
                        if (!isSpace && c != '/')
                            StartName(c, source);
                        break;
                    case State.Name:
                        if (isSpace || c == '/')
                            _state = State.AfterName;
                        else if (c == '=')
                            _state = State.BeforeValue;
                        else if (c == '>')
                        {
                            CloseTag(c, false);
                            return;
                        }
                        else
                            _name.Append(char.ToLowerInvariant(c));
                        break;
                    case State.AfterName:
                        if (c == '=')
                            _state = State.BeforeValue;
                        else if (c == '>')
                        {
                            CloseTag(c, false);
                            return;
                        }
                        else if (!isSpace && c != '/')
                            StartName(c, source);
                        break;
                    case State.BeforeValue:
                        if (c is '"' or '\'')
                        {
                            _quote = c;
                            _isQuoted = true;
                            _valueStart = _out.Length + 1;
                            _source = null;
                            _state = State.Quoted;
                        }
                        else if (c == '>')
                        {
                            CloseTag(c, false);
                            return;
                        }
                        else if (!isSpace)
                        {
                            _isQuoted = false;
                            _valueStart = _out.Length;
                            _source = source;
                            _state = State.Unquoted;
                        }
                        break;
                    case State.Quoted:
                        if (c == _quote)
                        {
                            var valueEnd = _out.Length;
                            _out.Append(c);
                            _state = State.BeforeName;
                            ExpandSource(valueEnd);
                            return;
                        }
                        _source ??= source;
                        break;
                    case State.Unquoted:
                        if (isSpace || c == '>')
                        {
                            ExpandSource(_out.Length);
                            if (c == '>')
                            {
                                CloseTag(c, false);
                                return;
                            }
                            _state = State.BeforeName;
                        }
                        else
                            _source ??= source;
                        break;
                    case State.Declaration:
                        _name.Append(c);
                        if (_name.Length == 2 && _name[0] == '-' && c == '-')
                            _state = State.Comment;
                        else if (c == '>')
                            _state = State.Data;
                        else if (!(_name.Length == 1 && c == '-'))
                            _state = State.Bogus;
                        break;
                    case State.Comment:
                        // _name keeps the text, so <!--> and --!> end it too
                        if (c == '>' && (EndsWith(_name, "--") || EndsWith(_name, "--!")))
                            _state = State.Data;
                        else
                            _name.Append(c);
                        break;
                    case State.Bogus:
                        if (c == '>')
                        {
                            _isEndTag = false;
                            _state = State.Data;
                        }
                        break;
                    case State.RawText:
                        if (_pending.Length == _tag.Length + 2)
                        {
                            if (isSpace || c is '/' or '>')
                            {
                                _pending.Clear();
                                _isEndTag = true;
                                _state = State.BeforeName;
                                if (c == '>')
                                {
                                    CloseTag(c, false);
                                    return;
                                }
                                break;
                            }
                            _pending.Clear();
                        }
                        var i = _pending.Length;
                        var expected = i == 0 ? '<' : i == 1 ? '/' : _tag[i - 2];
                        if (char.ToLowerInvariant(c) == expected)
                            _pending.Append(c);
                        else
                        {
                            _pending.Clear();
                            if (c == '<')
                                _pending.Append(c);
                        }
                        break;
                }
                _out.Append(c);
            }

            private static bool EndsWith(StringBuilder sb, string s)
            {
                if (sb.Length < s.Length)
                    return false;

                for (var i = 0; i < s.Length; ++i)
                    if (sb[sb.Length - s.Length + i] != s[i])
                        return false;

                return true;
            }

            private void StartName(char c, InsertedValue source)
            {
                _name.Clear().Append(char.ToLowerInvariant(c));
                _source = source;
                _state = State.Name;
            }

            private void CloseTag(char c, bool isSelfClosing)
            {
                _out.Append(c);
                var tag = _tag.ToString();
                _state = State.Data;
                if (tag is "svg" or "math")
                {
                    if (_isEndTag)
                        _foreign = Math.Max(0, _foreign - 1);
                    else if (!isSelfClosing)
                        ++_foreign;
                }
                else if (!_isEndTag && (tag == "script" || _foreign == 0 &&
                    tag is "style" or "textarea" or "title" or "xmp" or "iframe" or "noembed" or "noframes" or "noscript"))
                {
                    _state = State.RawText;
                    _pending.Clear();
                }
                _isEndTag = false;
                if (_state == State.Data)
                    FlushErrors();
            }

            // An image address from a string can use the path tokens
            private void ExpandSource(int valueEnd)
            {
                var source = _source;
                _source = null;
                if (source is null || _isEndTag || !_name.Equals("src") || !_tag.Equals("img"))
                    return;

                var length = valueEnd - _valueStart;
                var value = HttpUtility.HtmlDecode(_out.ToString(_valueStart, length));
                if (expandImage(source, value) is string expanded)
                    _out.Remove(_valueStart, length).Insert(_valueStart,
                        _isQuoted ? HttpUtility.HtmlAttributeEncode(expanded) : EncodeAll(expanded, true));
            }
        }
    }
}
