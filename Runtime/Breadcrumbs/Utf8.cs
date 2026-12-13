using System;
using System.Collections.Generic;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    // Encodes straight into a caller's buffer, so handing an entry to the native SDK allocates nothing.
    internal static class Utf8
    {
        // Writes at most destination.Length - 1 bytes, cut at a character boundary, then a NUL.
        public static int EncodeTerminated(string value, Span<byte> destination)
        {
            var written = Encode(value, destination.Slice(0, destination.Length - 1));
            destination[written] = 0;
            return written;
        }

        public static int Encode(string value, Span<byte> destination)
        {
            if (value == null)
            {
                return 0;
            }

            var max = destination.Length;
            var written = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c < 0x80)
                {
                    if (written == max)
                    {
                        return written;
                    }

                    destination[written++] = (byte)c;
                    continue;
                }

                var codePoint = CodePointAt(value, ref i);
                var size = Size(codePoint);
                if (written + size > max)
                {
                    return written;
                }

                Put(codePoint, destination.Slice(written));
                written += size;
            }

            return written;
        }

        // A compact JSON object of string values, or -1 when it does not fit whole in the destination.
        public static int EncodeJson(IReadOnlyDictionary<string, string> data, Span<byte> destination)
        {
            if (destination.Length < 2)
            {
                return -1;
            }

            var position = 0;
            destination[position++] = (byte)'{';
            var first = true;
            if (data is Dictionary<string, string> dictionary)
            {
                // Enumerated as the concrete type so the enumerator is not boxed.
                foreach (var pair in dictionary)
                {
                    if (!TryPutPair(pair.Key, pair.Value, ref first, destination, ref position))
                    {
                        return -1;
                    }
                }
            }
            else
            {
                foreach (var pair in data)
                {
                    if (!TryPutPair(pair.Key, pair.Value, ref first, destination, ref position))
                    {
                        return -1;
                    }
                }
            }

            return TryPut((byte)'}', destination, ref position) ? position : -1;
        }

        // Enough room for EncodeJson to write the whole object: a UTF-16 unit takes at most six bytes (\u001f).
        public static int JsonMaxBytes(IReadOnlyDictionary<string, string> data)
        {
            var total = 2;
            foreach (var pair in data)
            {
                if (pair.Key != null)
                {
                    total += 6 + 6 * (pair.Key.Length + (pair.Value?.Length ?? 0));
                }
            }

            return total;
        }

        private static bool TryPutPair(string key, string value, ref bool first, Span<byte> destination, ref int position)
        {
            if (key == null)
            {
                return true;
            }

            if (!first && !TryPut((byte)',', destination, ref position))
            {
                return false;
            }

            first = false;
            return TryPutString(key, destination, ref position) &&
                   TryPut((byte)':', destination, ref position) &&
                   TryPutString(value ?? string.Empty, destination, ref position);
        }

        private static bool TryPutString(string value, Span<byte> destination, ref int position)
        {
            if (!TryPut((byte)'"', destination, ref position))
            {
                return false;
            }

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c >= 0x20 && c < 0x80 && c != '"' && c != '\\')
                {
                    if (!TryPut((byte)c, destination, ref position))
                    {
                        return false;
                    }
                }
                else if (c == '"' || c == '\\')
                {
                    if (!TryPut((byte)'\\', destination, ref position) || !TryPut((byte)c, destination, ref position))
                    {
                        return false;
                    }
                }
                else if (c < 0x20)
                {
                    if (!TryPutEscapedControl(c, destination, ref position))
                    {
                        return false;
                    }
                }
                else
                {
                    var codePoint = CodePointAt(value, ref i);
                    var size = Size(codePoint);
                    if (position + size > destination.Length)
                    {
                        return false;
                    }

                    Put(codePoint, destination.Slice(position));
                    position += size;
                }
            }

            return TryPut((byte)'"', destination, ref position);
        }

        private static bool TryPutEscapedControl(char c, Span<byte> destination, ref int position)
        {
            byte shortForm;
            switch (c)
            {
                case '\n': shortForm = (byte)'n'; break;
                case '\r': shortForm = (byte)'r'; break;
                case '\t': shortForm = (byte)'t'; break;
                case '\b': shortForm = (byte)'b'; break;
                case '\f': shortForm = (byte)'f'; break;
                default: shortForm = 0; break;
            }

            if (shortForm != 0)
            {
                return TryPut((byte)'\\', destination, ref position) && TryPut(shortForm, destination, ref position);
            }

            if (position + 6 > destination.Length)
            {
                return false;
            }

            const string hex = "0123456789abcdef";
            destination[position++] = (byte)'\\';
            destination[position++] = (byte)'u';
            destination[position++] = (byte)'0';
            destination[position++] = (byte)'0';
            destination[position++] = (byte)hex[c >> 4];
            destination[position++] = (byte)hex[c & 0xF];
            return true;
        }

        private static bool TryPut(byte value, Span<byte> destination, ref int position)
        {
            if (position >= destination.Length)
            {
                return false;
            }

            destination[position++] = value;
            return true;
        }

        private static int CodePointAt(string value, ref int i)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                return char.ConvertToUtf32(c, value[++i]);
            }

            return char.IsSurrogate(c) ? 0xFFFD : c;
        }

        private static int Size(int codePoint)
        {
            return codePoint < 0x80 ? 1 : codePoint < 0x800 ? 2 : codePoint < 0x10000 ? 3 : 4;
        }

        private static void Put(int codePoint, Span<byte> destination)
        {
            if (codePoint < 0x80)
            {
                destination[0] = (byte)codePoint;
            }
            else if (codePoint < 0x800)
            {
                destination[0] = (byte)(0xC0 | (codePoint >> 6));
                destination[1] = (byte)(0x80 | (codePoint & 0x3F));
            }
            else if (codePoint < 0x10000)
            {
                destination[0] = (byte)(0xE0 | (codePoint >> 12));
                destination[1] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                destination[2] = (byte)(0x80 | (codePoint & 0x3F));
            }
            else
            {
                destination[0] = (byte)(0xF0 | (codePoint >> 18));
                destination[1] = (byte)(0x80 | ((codePoint >> 12) & 0x3F));
                destination[2] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                destination[3] = (byte)(0x80 | (codePoint & 0x3F));
            }
        }
    }
}
