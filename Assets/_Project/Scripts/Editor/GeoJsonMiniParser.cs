using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Self-contained Editor JSON reader and 2D ear-clipping polygon triangulator for GeoJSON/OSM import.
    /// Zero external JSON dependencies required.
    /// </summary>
    public static class GeoJsonMiniParser
    {
        public static object Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int idx = 0;
            return ParseValue(json, ref idx);
        }

        public static Dictionary<string, object> AsDict(object obj)
        {
            return obj as Dictionary<string, object>;
        }

        public static List<object> AsList(object obj)
        {
            return obj as List<object>;
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback = "")
        {
            if (dict == null || !dict.TryGetValue(key, out object val) || val == null) return fallback;
            return val as string ?? val.ToString();
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double fallback = 0.0)
        {
            if (dict == null || !dict.TryGetValue(key, out object val) || val == null) return fallback;
            if (val is double d) return d;
            if (val is long l) return l;
            if (double.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)) return parsed;
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback = 0)
        {
            if (dict == null || !dict.TryGetValue(key, out object val) || val == null) return fallback;
            if (val is long l) return (int)l;
            if (val is double d) return (int)Math.Round(d);
            return ExtractFirstInt(val.ToString(), fallback);
        }

        public static int ExtractFirstInt(string text, int fallback = 0)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            int val = 0;
            bool found = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '0' && c <= '9')
                {
                    val = val * 10 + (c - '0');
                    found = true;
                }
                else if (found)
                {
                    break;
                }
            }

            return found ? val : fallback;
        }

        public static bool TryReadCoordPair(object coordObj, out double lon, out double lat)
        {
            lon = 0.0;
            lat = 0.0;
            if (coordObj is List<object> pair && pair.Count >= 2)
            {
                lon = ToDouble(pair[0]);
                lat = ToDouble(pair[1]);
                return true;
            }

            return false;
        }

        public static double ToDouble(object val)
        {
            if (val is double d) return d;
            if (val is long l) return l;
            if (val != null && double.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            {
                return parsed;
            }

            return 0.0;
        }

        /// <summary>
        /// Computes signed 2D area in XZ plane. Negative = Clockwise when viewed from +Y (top-down).
        /// </summary>
        public static float ComputeSignedAreaXZ(List<Vector2> poly)
        {
            double sum = 0.0;
            int count = poly.Count;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % count];
                sum += (double)a.x * b.y - (double)b.x * a.y;
            }

            return (float)(sum * 0.5);
        }

        /// <summary>
        /// Enforces Clockwise order in XZ plane (negative signed area) and removes duplicate vertices.
        /// </summary>
        public static bool CleanAndOrientPolygonXZ(List<Vector2> pts, float minEdgeLen = 0.25f)
        {
            if (pts == null || pts.Count < 3) return false;

            // Strip duplicate closing vertex if present
            if ((pts[0] - pts[pts.Count - 1]).sqrMagnitude < minEdgeLen * minEdgeLen)
            {
                pts.RemoveAt(pts.Count - 1);
            }

            // Deduplicate consecutive near-identical vertices
            float minSq = minEdgeLen * minEdgeLen;
            for (int i = pts.Count - 1; i > 0; i--)
            {
                if ((pts[i] - pts[i - 1]).sqrMagnitude < minSq)
                {
                    pts.RemoveAt(i);
                }
            }

            if (pts.Count < 3) return false;

            float area = ComputeSignedAreaXZ(pts);
            if (Mathf.Abs(area) < 2.0f) return false;

            // Enforce CW (negative signed area in (x, z) so +Y roof faces up and walls point outward)
            if (area > 0f)
            {
                pts.Reverse();
            }

            return true;
        }

        /// <summary>
        /// Ear-clipping 2D triangulator for simple concave/convex CW polygons in XZ.
        /// Produces CW triangle index triples facing +Y.
        /// </summary>
        public static void TriangulateClockwiseXZ(List<Vector2> poly, List<int> outIndices)
        {
            outIndices.Clear();
            int n = poly.Count;
            if (n < 3) return;
            if (n == 3)
            {
                outIndices.Add(0);
                outIndices.Add(1);
                outIndices.Add(2);
                return;
            }

            List<int> rem = new List<int>(n);
            for (int i = 0; i < n; i++) rem.Add(i);

            int guard = n * n;
            int idx = 0;
            while (rem.Count > 3 && guard-- > 0)
            {
                int m = rem.Count;
                bool clipped = false;

                for (int k = 0; k < m; k++)
                {
                    int cur = (idx + k) % m;
                    int prev = (cur - 1 + m) % m;
                    int next = (cur + 1) % m;

                    int ia = rem[prev];
                    int ib = rem[cur];
                    int ic = rem[next];

                    Vector2 a = poly[ia];
                    Vector2 b = poly[ib];
                    Vector2 c = poly[ic];

                    // For CW winding in XZ, convex corner satisfies Cross2D(b - a, c - b) < 0
                    float cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (cross >= -0.00001f) continue;

                    bool containsAny = false;
                    for (int t = 0; t < m; t++)
                    {
                        if (t == prev || t == cur || t == next) continue;
                        if (PointInTriangle2D(poly[rem[t]], a, b, c))
                        {
                            containsAny = true;
                            break;
                        }
                    }

                    if (!containsAny)
                    {
                        outIndices.Add(ia);
                        outIndices.Add(ib);
                        outIndices.Add(ic);
                        rem.RemoveAt(cur);
                        idx = cur % rem.Count;
                        clipped = true;
                        break;
                    }
                }

                if (!clipped) break;
            }

            if (rem.Count == 3)
            {
                outIndices.Add(rem[0]);
                outIndices.Add(rem[1]);
                outIndices.Add(rem[2]);
            }
        }

        private static bool PointInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float c1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            float c2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            float c3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            return c1 <= 0f && c2 <= 0f && c3 <= 0f;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                else break;
            }
        }

        private static object ParseValue(string s, ref int i)
        {
            SkipWhitespace(s, ref i);
            if (i >= s.Length) return null;

            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't') { i += 4; return true; }
            if (c == 'f') { i += 5; return false; }
            if (c == 'n') { i += 4; return null; }
            return ParseNumber(s, ref i);
        }

        private static Dictionary<string, object> ParseObject(string s, ref int i)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>(8);
            i++; // '{'
            while (i < s.Length)
            {
                SkipWhitespace(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return dict; }

                string key = ParseString(s, ref i);
                SkipWhitespace(s, ref i);
                if (i < s.Length && s[i] == ':') i++;

                object val = ParseValue(s, ref i);
                if (key != null) dict[key] = val;

                SkipWhitespace(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }

            return dict;
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            List<object> list = new List<object>(4);
            i++; // '['
            while (i < s.Length)
            {
                SkipWhitespace(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }

                list.Add(ParseValue(s, ref i));

                SkipWhitespace(s, ref i);
                if (i < s.Length && s[i] == ',') i++;
            }

            return list;
        }

        private static string ParseString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') return null;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length)
                {
                    char esc = s[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= s.Length)
                            {
                                string hex = s.Substring(i, 4);
                                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                                    sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static object ParseNumber(string s, ref int i)
        {
            int start = i;
            bool isFloat = false;
            while (i < s.Length)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '-') { i++; continue; }
                if (c == '.' || c == 'e' || c == 'E' || c == '+') { isFloat = true; i++; continue; }
                break;
            }

            string slice = s.Substring(start, i - start);
            if (!isFloat && long.TryParse(slice, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l))
                return l;
            if (double.TryParse(slice, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                return d;
            return 0.0;
        }
    }
}
