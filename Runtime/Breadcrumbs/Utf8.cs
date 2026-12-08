using System.Collections.Generic;

namespace BugSplatUnity.Runtime.Breadcrumbs
{
    // Encodes straight into a caller's buffer, so writing an entry allocates nothing.
    internal static class Utf8
    {
        public static int Encode(string value, byte[] destination, int offset, int max, out bool truncated)
        {
            truncated = false;
            if (value == null)
            {
                return 0;
            }

            var written = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c < 0x80)
                {
                    if (written == max)
                    {
                        truncated = true;
                        return written;
                    }

                    destination[offset + written++] = (byte)c;
                    continue;
                }

                var codePoint = CodePointAt(value, ref i);
                var size = Size(codePoint);
                if (written + size > max)
                {
                    truncated = true;
                    return written;
                }

                Put(codePoint, destination, offset + written);
                written += size;
            }

            return written;
        }

        // A compact JSON object of string values, or -1 when it does not fit whole in max bytes.
        public static int EncodeJson(IReadOnlyDictionary<string, string> data, byte[] destination, int offset, int max)
        {
            if (max < 2)
            {
                return -1;
            }

            var position = offset;
            var end = offset + max;
            destination[position++] = (byte)'{';
            var first = true;
            if (data is Dictionary<string, string> dictionary)
            {
                // Enumerated as the concrete type so the enumerator is not boxed.
                foreach (var pair in dictionary)
                {
                    if (!TryPutPair(pair.Key, pair.Value, ref first, destination, ref position, end))
                    {
                        return -1;
                    }
                }
            }
            else
            {
                foreach (var pair in data)
                {
                    if (!TryPutPair(pair.Key, pair.Value, ref first, destination, ref position, end))
                    {
                        return -1;
                    }
                }
            }

            if (!TryPut((byte)'}', destination, ref position, end))
            {
                return -1;
            }

            return position - offset;
        }

        private static bool TryPutPair(string key, string value, ref bool first, byte[] destination, ref int position, int end)
        {
            if (key == null)
            {
                return true;
            }

            if (!first && !TryPut((byte)',', destination, ref position, end))
            {
                return false;
            }

            first = false;
            return TryPutString(key, destination, ref position, end) &&
                   TryPut((byte)':', destination, ref position, end) &&
                   TryPutString(value ?? string.Empty, destination, ref position, end);
        }

        private static bool TryPutString(string value, byte[] destination, ref int position, int end)
        {
            if (!TryPut((byte)'"', destination, ref position, end))
            {
                return false;
            }

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c >= 0x20 && c < 0x80 && c != '"' && c != '\\')
                {
                    if (position == end)
                    {
                        return false;
                    }

                    destination[position++] = (byte)c;
                }
                else if (c == '"' || c == '\\')
                {
                    if (!TryPut((byte)'\\', destination, ref position, end) || !TryPut((byte)c, destination, ref position, end))
                    {
                        return false;
                    }
                }
                else if (c < 0x20)
                {
                    if (!TryPutEscapedControl(c, destination, ref position, end))
                    {
                        return false;
                    }
                }
                else
                {
                    var codePoint = CodePointAt(value, ref i);
                    var size = Size(codePoint);
                    if (position + size > end)
                    {
                        return false;
                    }

                    Put(codePoint, destination, position);
                    position += size;
                }
            }

            return TryPut((byte)'"', destination, ref position, end);
        }

        private static bool TryPutEscapedControl(char c, byte[] destination, ref int position, int end)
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
                return TryPut((byte)'\\', destination, ref position, end) && TryPut(shortForm, destination, ref position, end);
            }

            if (position + 6 > end)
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

        private static bool TryPut(byte value, byte[] destination, ref int position, int end)
        {
            if (position >= end)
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

        private static void Put(int codePoint, byte[] destination, int offset)
        {
            if (codePoint < 0x80)
            {
                destination[offset] = (byte)codePoint;
            }
            else if (codePoint < 0x800)
            {
                destination[offset] = (byte)(0xC0 | (codePoint >> 6));
                destination[offset + 1] = (byte)(0x80 | (codePoint & 0x3F));
            }
            else if (codePoint < 0x10000)
            {
                destination[offset] = (byte)(0xE0 | (codePoint >> 12));
                destination[offset + 1] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                destination[offset + 2] = (byte)(0x80 | (codePoint & 0x3F));
            }
            else
            {
                destination[offset] = (byte)(0xF0 | (codePoint >> 18));
                destination[offset + 1] = (byte)(0x80 | ((codePoint >> 12) & 0x3F));
                destination[offset + 2] = (byte)(0x80 | ((codePoint >> 6) & 0x3F));
                destination[offset + 3] = (byte)(0x80 | (codePoint & 0x3F));
            }
        }
    }
}
