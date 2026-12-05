using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Y4NGZType05
{
    /// <summary>A cue or event table that cannot be read or compiled; the message names the cue, node or character offset.</summary>
    internal sealed class Type05CueDataException : Exception
    {
        public Type05CueDataException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// A small JSON reader: objects become ordinal-keyed dictionaries in file order, arrays List&lt;object&gt;, numbers double,
    /// strings string, true and false bool, null null. Trailing text after the value, duplicate keys and malformed text throw
    /// Type05CueDataException with the character offset.
    /// </summary>
    internal sealed class Type05JsonReader
    {
        private const int MaxNesting = 64;
        private readonly string _text;
        private int _pos;

        private Type05JsonReader(string text)
        {
            _text = text;
        }

        public static object Parse(string text)
        {
            if (text == null)
            {
                throw new Type05CueDataException("JSON error: no text.");
            }

            var reader = new Type05JsonReader(text);
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                reader._pos = 1;
            }

            object value = reader.ReadValue(0);
            reader.SkipSpace();
            if (reader._pos != text.Length)
            {
                throw reader.Error("unexpected text after the value");
            }

            return value;
        }

        private Type05CueDataException Error(string what) =>
            new Type05CueDataException($"JSON error at character {_pos}: {what}.");

        private void SkipSpace()
        {
            while (_pos < _text.Length)
            {
                char c = _text[_pos];
                if (c != ' ' && c != '\t' && c != '\r' && c != '\n')
                {
                    return;
                }

                _pos++;
            }
        }

        private object ReadValue(int depth)
        {
            SkipSpace();
            if (_pos >= _text.Length)
            {
                throw Error("the text ends where a value is expected");
            }

            if (depth > MaxNesting)
            {
                throw Error("nesting is too deep");
            }

            char c = _text[_pos];
            switch (c)
            {
                case '{':
                    return ReadObject(depth);
                case '[':
                    return ReadArray(depth);
                case '"':
                    return ReadString();
                case 't':
                    ReadWord("true");
                    return true;
                case 'f':
                    ReadWord("false");
                    return false;
                case 'n':
                    ReadWord("null");
                    return null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        return ReadNumber();
                    }

                    throw Error($"unexpected character '{c}'");
            }
        }

        private void ReadWord(string word)
        {
            if (string.CompareOrdinal(_text, _pos, word, 0, word.Length) != 0)
            {
                throw Error($"expected '{word}'");
            }

            _pos += word.Length;
        }

        private Dictionary<string, object> ReadObject(int depth)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            _pos++;
            SkipSpace();
            if (_pos < _text.Length && _text[_pos] == '}')
            {
                _pos++;
                return result;
            }

            while (true)
            {
                SkipSpace();
                if (_pos >= _text.Length || _text[_pos] != '"')
                {
                    throw Error("expected a quoted key");
                }

                int keyPos = _pos;
                string key = ReadString();
                SkipSpace();
                if (_pos >= _text.Length || _text[_pos] != ':')
                {
                    throw Error("expected ':' after the key");
                }

                _pos++;
                object value = ReadValue(depth + 1);
                if (result.ContainsKey(key))
                {
                    _pos = keyPos;
                    throw Error($"duplicate key '{key}'");
                }

                result.Add(key, value);
                SkipSpace();
                if (_pos >= _text.Length)
                {
                    throw Error("the text ends inside an object");
                }

                if (_text[_pos] == ',')
                {
                    _pos++;
                    continue;
                }

                if (_text[_pos] == '}')
                {
                    _pos++;
                    return result;
                }

                throw Error("expected ',' or '}'");
            }
        }

        private List<object> ReadArray(int depth)
        {
            var result = new List<object>();
            _pos++;
            SkipSpace();
            if (_pos < _text.Length && _text[_pos] == ']')
            {
                _pos++;
                return result;
            }

            while (true)
            {
                result.Add(ReadValue(depth + 1));
                SkipSpace();
                if (_pos >= _text.Length)
                {
                    throw Error("the text ends inside an array");
                }

                if (_text[_pos] == ',')
                {
                    _pos++;
                    continue;
                }

                if (_text[_pos] == ']')
                {
                    _pos++;
                    return result;
                }

                throw Error("expected ',' or ']'");
            }
        }

        private string ReadString()
        {
            _pos++;
            int start = _pos;
            StringBuilder builder = null;
            while (true)
            {
                if (_pos >= _text.Length)
                {
                    throw Error("the text ends inside a string");
                }

                char c = _text[_pos];
                if (c == '"')
                {
                    string tail = _text.Substring(start, _pos - start);
                    _pos++;
                    return builder == null ? tail : builder.Append(tail).ToString();
                }

                if (c < ' ')
                {
                    throw Error("a control character in a string");
                }

                if (c != '\\')
                {
                    _pos++;
                    continue;
                }

                builder = (builder ?? new StringBuilder()).Append(_text, start, _pos - start);
                _pos++;
                if (_pos >= _text.Length)
                {
                    throw Error("the text ends inside an escape");
                }

                char escape = _text[_pos++];
                switch (escape)
                {
                    case '"':
                    case '\\':
                    case '/':
                        builder.Append(escape);
                        break;
                    case 'b':
                        builder.Append('\b');
                        break;
                    case 'f':
                        builder.Append('\f');
                        break;
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    case 'u':
                        builder.Append(ReadHex4());
                        break;
                    default:
                        _pos--;
                        throw Error($"unknown escape '\\{escape}'");
                }

                start = _pos;
            }
        }

        private char ReadHex4()
        {
            if (_pos + 4 > _text.Length)
            {
                throw Error("the text ends inside a \\u escape");
            }

            int code = 0;
            for (int i = 0; i < 4; i++)
            {
                char h = _text[_pos + i];
                int digit = h >= '0' && h <= '9' ? h - '0' : h >= 'a' && h <= 'f' ? h - 'a' + 10 : h >= 'A' && h <= 'F' ? h - 'A' + 10 : -1;
                if (digit < 0)
                {
                    _pos += i;
                    throw Error("a \\u escape needs four hex digits");
                }

                code = code * 16 + digit;
            }

            _pos += 4;
            return (char)code;
        }

        private double ReadNumber()
        {
            int start = _pos;
            if (_text[_pos] == '-')
            {
                _pos++;
            }

            if (_pos >= _text.Length || _text[_pos] < '0' || _text[_pos] > '9')
            {
                throw Error("a number needs a digit");
            }

            if (_text[_pos] == '0')
            {
                _pos++;
            }
            else
            {
                SkipDigits();
            }

            if (_pos < _text.Length && _text[_pos] == '.')
            {
                _pos++;
                if (_pos >= _text.Length || _text[_pos] < '0' || _text[_pos] > '9')
                {
                    throw Error("a fraction needs a digit");
                }

                SkipDigits();
            }

            if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
            {
                _pos++;
                if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-'))
                {
                    _pos++;
                }

                if (_pos >= _text.Length || _text[_pos] < '0' || _text[_pos] > '9')
                {
                    throw Error("an exponent needs a digit");
                }

                SkipDigits();
            }

            double value;
            if (!double.TryParse(_text.Substring(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                || double.IsInfinity(value))
            {
                _pos = start;
                throw Error("the number is out of range");
            }

            return value;
        }

        private void SkipDigits()
        {
            while (_pos < _text.Length && _text[_pos] >= '0' && _text[_pos] <= '9')
            {
                _pos++;
            }
        }
    }

    internal enum Type05NodeKind : byte
    {
        Mixer,
        Random,
        WavePlayer,
        Delay,
        Modulator,
        Enveloper,
        DistanceCrossFade,
    }

    /// <summary>One cue graph node as the table states it; fields that do not apply to the kind stay default.</summary>
    internal sealed class Type05RawNode
    {
        public int Id;
        public Type05NodeKind Kind;
        public int[] Children;

        /// <summary>Mixer InputVolume or Random Weights, index-aligned with Children; a missing entry is 1.</summary>
        public double[] Values;

        /// <summary>Delay bounds, or Modulator volume bounds.</summary>
        public double Min;
        public double Max;

        public double PitchMin;
        public double PitchMax;

        /// <summary>DistanceCrossFade bands in metres, index-aligned with Children.</summary>
        public Type05CrossFade[] Fades;

        public Type05Curve VolumeCurve;
        public Type05Curve PitchCurve;

        public string File;
        public float Duration;
    }

    internal sealed class Type05RawCue
    {
        public string Name;
        public double Volume;

        /// <summary>Source units.</summary>
        public double MaxDistance;

        public int Root;

        /// <summary>One gain per distance stop, or null.</summary>
        public float[] DistanceGains;

        /// <summary>Ascending node id.</summary>
        public SortedList<int, Type05RawNode> Nodes;
    }

    internal readonly struct Type05RawSoundEvent
    {
        public readonly float Time;
        public readonly string Cue;
        public readonly float Volume;
        public readonly float Pitch;
        public readonly Type05FootSide Side;

        public Type05RawSoundEvent(float time, string cue, float volume, float pitch, Type05FootSide side)
        {
            Time = time;
            Cue = cue;
            Volume = volume;
            Pitch = pitch;
            Side = side;
        }
    }

    /// <summary>A catch event of a clip: the effect it fires at Time seconds into the clip.</summary>
    internal readonly struct Type05RawGameplayEvent
    {
        public readonly float Time;
        public readonly Type05CatchEffect Effect;

        public Type05RawGameplayEvent(float time, Type05CatchEffect effect)
        {
            Time = time;
            Effect = effect;
        }
    }

    internal sealed class Type05RawTables
    {
        /// <summary>Source units.</summary>
        public double[] DistanceStops;

        public List<Type05RawCue> Cues;

        /// <summary>Clip name to its sound events the addon uses, in file order.</summary>
        public Dictionary<string, List<Type05RawSoundEvent>> Clips;

        /// <summary>Clip name to its catch events the addon uses (pickup, throw, damage, release), in file order; a clip with none has no entry.</summary>
        public Dictionary<string, List<Type05RawGameplayEvent>> Gameplay;
    }

    /// <summary>Reads the cue and event tables into the raw model, checking each value's type and presence.</summary>
    internal static class Type05CueTables
    {
        public static Type05RawTables Read(string cuesJson, string eventsJson)
        {
            Dictionary<string, object> cuesRoot = Obj(Type05JsonReader.Parse(cuesJson), "cues table");
            var tables = new Type05RawTables
            {
                DistanceStops = Numbers(Get(cuesRoot, "distance_stops", "cues table"), "cues table distance_stops"),
                Cues = new List<Type05RawCue>(),
                Clips = new Dictionary<string, List<Type05RawSoundEvent>>(StringComparer.Ordinal),
                Gameplay = new Dictionary<string, List<Type05RawGameplayEvent>>(StringComparer.Ordinal),
            };
            for (int i = 1; i < tables.DistanceStops.Length; i++)
            {
                if (tables.DistanceStops[i] < tables.DistanceStops[i - 1])
                {
                    throw new Type05CueDataException("cues table distance_stops must not decrease.");
                }
            }

            foreach (KeyValuePair<string, object> entry in Obj(Get(cuesRoot, "cues", "cues table"), "cues table cues"))
            {
                if (entry.Key.Length == 0)
                {
                    throw new Type05CueDataException("cues table has a cue with an empty name.");
                }

                tables.Cues.Add(ReadCue(entry.Key, entry.Value, tables.DistanceStops));
            }

            Dictionary<string, object> eventsRoot = Obj(Type05JsonReader.Parse(eventsJson), "events table");
            foreach (KeyValuePair<string, object> clip in Obj(Get(eventsRoot, "clips", "events table"), "events table clips"))
            {
                var sounds = new List<Type05RawSoundEvent>();
                List<Type05RawGameplayEvent> gameplay = null;
                string where = $"events table clip '{clip.Key}'";
                foreach (object item in Arr(clip.Value, where))
                {
                    Dictionary<string, object> e = Obj(item, where + " event");
                    if (!(e.TryGetValue("kind", out object kind) && kind is string k))
                    {
                        continue;
                    }

                    Type05CatchEffect effect = GameplayEffect(k);
                    if (k != "sound" && effect == Type05CatchEffect.None)
                    {
                        continue;
                    }

                    if (!(e.TryGetValue("used_by_addon", out object used) && used is bool u && u))
                    {
                        continue;
                    }

                    if (effect != Type05CatchEffect.None)
                    {
                        float at = (float)Num(Get(e, "time", where), where + " time");
                        if (!(at >= 0f) || float.IsInfinity(at))
                        {
                            throw new Type05CueDataException($"{where}, {k} event: the event time must be a number of seconds from 0.");
                        }

                        (gameplay ?? (gameplay = new List<Type05RawGameplayEvent>())).Add(new Type05RawGameplayEvent(at, effect));
                        continue;
                    }

                    string cue = Str(Get(e, "cue", where), where + " cue");
                    float time = (float)Num(Get(e, "time", where), where + " time");
                    if (!(time >= 0f) || float.IsInfinity(time))
                    {
                        throw new Type05CueDataException($"{where}, cue '{cue}': the event time must be a number of seconds from 0.");
                    }

                    Type05FootSide side = Type05FootSide.None;
                    if (e.TryGetValue("side", out object sideValue) && sideValue != null)
                    {
                        string s = Str(sideValue, where + " side");
                        side = s == "l" ? Type05FootSide.Left : s == "r" ? Type05FootSide.Right
                            : throw new Type05CueDataException($"{where}, cue '{cue}': the side must be \"l\" or \"r\".");
                    }

                    sounds.Add(new Type05RawSoundEvent(
                        time, cue, (float)Num(Get(e, "volume", where), where + " volume"), (float)Num(Get(e, "pitch", where), where + " pitch"), side));
                }

                tables.Clips.Add(clip.Key, sounds);
                if (gameplay != null)
                {
                    tables.Gameplay.Add(clip.Key, gameplay);
                }
            }

            return tables;
        }

        private static Type05CatchEffect GameplayEffect(string kind)
        {
            switch (kind)
            {
                case "grab_pickup":
                    return Type05CatchEffect.Pickup;
                case "grab_throw":
                    return Type05CatchEffect.Launch;
                case "damage":
                    return Type05CatchEffect.Damage;
                case "release_victim":
                    return Type05CatchEffect.Release;
                default:
                    return Type05CatchEffect.None;
            }
        }

        private static Type05RawCue ReadCue(string name, object value, double[] stops)
        {
            string where = $"cue '{name}'";
            Dictionary<string, object> o = Obj(value, where);
            var cue = new Type05RawCue
            {
                Name = name,
                Volume = Num(Get(o, "volume", where), where + " volume"),
                MaxDistance = Num(Get(o, "max_distance", where), where + " max_distance"),
                Root = Int(Num(Get(o, "root", where), where + " root"), where + " root"),
                Nodes = new SortedList<int, Type05RawNode>(),
            };
            if (!(cue.MaxDistance > 0.0))
            {
                throw new Type05CueDataException($"{where}: max_distance must be above 0.");
            }

            if (o.TryGetValue("distance_gains", out object gains) && gains != null)
            {
                double[] row = Numbers(gains, where + " distance_gains");
                if (row.Length != stops.Length)
                {
                    throw new Type05CueDataException($"{where}: distance_gains has {row.Length} entries for {stops.Length} distance stops.");
                }

                cue.DistanceGains = new float[row.Length];
                for (int i = 0; i < row.Length; i++)
                {
                    cue.DistanceGains[i] = (float)row[i];
                }
            }

            foreach (KeyValuePair<string, object> entry in Obj(Get(o, "nodes", where), where + " nodes"))
            {
                if (!int.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                {
                    throw new Type05CueDataException($"{where}: node id '{entry.Key}' is not a non-negative number.");
                }

                cue.Nodes.Add(id, ReadNode(name, id, entry.Value));
            }

            return cue;
        }

        private static Type05RawNode ReadNode(string cue, int id, object value)
        {
            string where = $"cue '{cue}' node {id}";
            Dictionary<string, object> o = Obj(value, where);
            string type = Str(Get(o, "type", where), where + " type");
            var node = new Type05RawNode { Id = id };
            switch (type)
            {
                case "Mixer": node.Kind = Type05NodeKind.Mixer; break;
                case "Random": node.Kind = Type05NodeKind.Random; break;
                case "WavePlayer": node.Kind = Type05NodeKind.WavePlayer; break;
                case "Delay": node.Kind = Type05NodeKind.Delay; break;
                case "Modulator": node.Kind = Type05NodeKind.Modulator; break;
                case "Enveloper": node.Kind = Type05NodeKind.Enveloper; break;
                case "DistanceCrossFade": node.Kind = Type05NodeKind.DistanceCrossFade; break;
                default: throw new Type05CueDataException($"{where}: unknown node type '{type}'.");
            }

            double[] children = Numbers(Get(o, "children", where), where + " children");
            node.Children = new int[children.Length];
            for (int i = 0; i < children.Length; i++)
            {
                node.Children[i] = Int(children[i], where + " children");
            }

            Dictionary<string, object> props = o.TryGetValue("props", out object p) && p != null ? Obj(p, where + " props") : new Dictionary<string, object>();
            switch (node.Kind)
            {
                case Type05NodeKind.Mixer:
                    node.Values = Fill(props, "InputVolume", node.Children.Length, where);
                    break;
                case Type05NodeKind.Random:
                    node.Values = Fill(props, "Weights", node.Children.Length, where);
                    break;
                case Type05NodeKind.WavePlayer:
                    Dictionary<string, object> wave = Obj(Get(o, "wave", where), where + " wave");
                    node.File = Str(Get(wave, "file", where + " wave"), where + " wave.file");
                    if (node.File.Length == 0)
                    {
                        throw new Type05CueDataException($"{where}: wave.file is empty.");
                    }

                    node.Duration = (float)Num(Get(wave, "duration", where + " wave"), where + " wave.duration");
                    if (!(node.Duration >= 0f))
                    {
                        throw new Type05CueDataException($"{where}: wave.duration must be seconds from 0.");
                    }

                    break;
                case Type05NodeKind.Delay:
                    node.Min = Num(Get(props, "DelayMin", where + " props"), where + " DelayMin");
                    node.Max = Num(Get(props, "DelayMax", where + " props"), where + " DelayMax");
                    break;
                case Type05NodeKind.Modulator:
                    node.Min = Num(Get(props, "VolumeMin", where + " props"), where + " VolumeMin");
                    node.Max = Num(Get(props, "VolumeMax", where + " props"), where + " VolumeMax");
                    node.PitchMin = props.TryGetValue("PitchMin", out object pmin) ? Num(pmin, where + " PitchMin") : 0.95;
                    node.PitchMax = props.TryGetValue("PitchMax", out object pmax) ? Num(pmax, where + " PitchMax") : 1.05;
                    break;
                case Type05NodeKind.Enveloper:
                    node.VolumeCurve = ReadCurve(props, "VolumeCurve", where);
                    node.PitchCurve = ReadCurve(props, "PitchCurve", where);
                    break;
                case Type05NodeKind.DistanceCrossFade:
                    List<object> inputs = Arr(Get(props, "CrossFadeInput", where + " props"), where + " CrossFadeInput");
                    if (inputs.Count != node.Children.Length)
                    {
                        throw new Type05CueDataException($"{where}: CrossFadeInput has {inputs.Count} entries for {node.Children.Length} children.");
                    }

                    node.Fades = new Type05CrossFade[inputs.Count];
                    for (int i = 0; i < inputs.Count; i++)
                    {
                        string input = $"{where} CrossFadeInput[{i}]";
                        Dictionary<string, object> f = Obj(inputs[i], input);
                        node.Fades[i] = new Type05CrossFade(
                            Type05AudioRules.CentimetresToMetres(Num(Get(f, "FadeInDistanceStart", input), input + " FadeInDistanceStart")),
                            Type05AudioRules.CentimetresToMetres(Num(Get(f, "FadeInDistanceEnd", input), input + " FadeInDistanceEnd")),
                            Type05AudioRules.CentimetresToMetres(Num(Get(f, "FadeOutDistanceStart", input), input + " FadeOutDistanceStart")),
                            Type05AudioRules.CentimetresToMetres(Num(Get(f, "FadeOutDistanceEnd", input), input + " FadeOutDistanceEnd")),
                            (float)Num(Get(f, "Volume", input), input + " Volume"));
                    }

                    break;
            }

            return node;
        }

        // An array index-aligned with the children; entries the table omits are 1.
        private static double[] Fill(Dictionary<string, object> props, string key, int count, string where)
        {
            var values = new double[count];
            for (int i = 0; i < count; i++)
            {
                values[i] = 1.0;
            }

            if (props.TryGetValue(key, out object raw) && raw != null)
            {
                double[] given = Numbers(raw, $"{where} {key}");
                Array.Copy(given, values, Math.Min(given.Length, count));
            }

            return values;
        }

        private static Type05Curve ReadCurve(Dictionary<string, object> props, string key, string where)
        {
            if (!props.TryGetValue(key, out object raw) || raw == null)
            {
                return new Type05Curve(Array.Empty<Type05CurveKey>());
            }

            string curve = $"{where} {key}";
            Dictionary<string, object> data = Obj(Get(Obj(raw, curve), "EditorCurveData", curve), curve);
            List<object> keys = Arr(Get(data, "Keys", curve + " EditorCurveData"), curve + " Keys");
            var result = new Type05CurveKey[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                string at = $"{curve} key {i}";
                Dictionary<string, object> k = Obj(keys[i], at);
                string mode = Str(Get(k, "InterpMode", at), at + " InterpMode");
                Type05CurveMode interp = mode == "RCIM_Linear" ? Type05CurveMode.Linear : mode == "RCIM_Cubic" ? Type05CurveMode.Cubic
                    : mode == "RCIM_Constant" ? Type05CurveMode.Constant : throw new Type05CueDataException($"{at}: unknown InterpMode '{mode}'.");
                result[i] = new Type05CurveKey(
                    (float)Num(Get(k, "Time", at), at + " Time"),
                    (float)Num(Get(k, "Value", at), at + " Value"),
                    (float)Num(Get(k, "ArriveTangent", at), at + " ArriveTangent"),
                    (float)Num(Get(k, "LeaveTangent", at), at + " LeaveTangent"),
                    interp);
                if (i > 0 && result[i].Time < result[i - 1].Time)
                {
                    throw new Type05CueDataException($"{at}: key times must not decrease.");
                }
            }

            return new Type05Curve(result);
        }

        private static object Get(Dictionary<string, object> o, string key, string where)
        {
            if (!o.TryGetValue(key, out object value))
            {
                throw new Type05CueDataException($"{where}: '{key}' is missing.");
            }

            return value;
        }

        private static Dictionary<string, object> Obj(object value, string what) =>
            value as Dictionary<string, object> ?? throw new Type05CueDataException($"{what} must be an object.");

        private static List<object> Arr(object value, string what) =>
            value as List<object> ?? throw new Type05CueDataException($"{what} must be an array.");

        private static string Str(object value, string what) =>
            value as string ?? throw new Type05CueDataException($"{what} must be a string.");

        private static double Num(object value, string what) =>
            value is double d ? d : throw new Type05CueDataException($"{what} must be a number.");

        private static int Int(double d, string what)
        {
            if (d != Math.Floor(d) || d < -1.0 || d > int.MaxValue)
            {
                throw new Type05CueDataException($"{what} must be a whole number, got {d.ToString(CultureInfo.InvariantCulture)}.");
            }

            return (int)d;
        }

        private static double[] Numbers(object value, string what)
        {
            List<object> list = Arr(value, what);
            var numbers = new double[list.Count];
            for (int i = 0; i < numbers.Length; i++)
            {
                numbers[i] = Num(list[i], $"{what}[{i}]");
            }

            return numbers;
        }
    }
}
