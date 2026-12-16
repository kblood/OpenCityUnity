using System;
using System.Collections.Generic;
using GameSystems.Radio;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Radio
{
    /// <summary>Resources/Radio/stations.json (OpenCity's radio manifest, version 1) read into the radio kit's stations.</summary>
    public static class RadioStations
    {
        public const string Resource = "Radio/stations";

        public static List<RadioStation> Load(List<string> problems)
        {
            var text = Resources.Load<TextAsset>(Resource);
            if (text == null) { problems.Add($"no Resources/{Resource}.json"); return new List<RadioStation>(); }
            return Parse(text.text, problems);
        }

        public static List<RadioStation> Parse(string json, List<string> problems)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "radio manifest");
            var raw = new List<RawRadioStation>();
            foreach (object o in Jn.Arr(root, "stations"))
            {
                if (o is not Dictionary<string, object> s) { raw.Add(null); continue; }
                raw.Add(new RawRadioStation
                {
                    Id = Jn.OptStr(s, "id"), Name = Jn.OptStr(s, "name"), Frequency = Jn.OptStr(s, "frequency"), Genre = Jn.OptStr(s, "genre"),
                    Mood = Jn.OptStr(s, "mood"), Color = Jn.OptStr(s, "color"), Gain = Jn.Num(s, "gain", double.NaN),
                    TracksPerBreak = Jn.Num(s, "tracksPerBreak", double.NaN), AdEvery = Jn.Num(s, "adEvery", double.NaN),
                    Placeholder = Jn.Opt(s, "placeholder") is bool p && p,
                    Tracks = Clips(s, "tracks"), Dj = Clips(s, "dj"), Ads = Clips(s, "ads"),
                });
            }
            return RadioManifest.Normalize(raw, problems);
        }

        static List<RawRadioClip> Clips(Dictionary<string, object> s, string key)
        {
            var list = new List<RawRadioClip>();
            if (Jn.Opt(s, key) is not List<object> items) return list;
            foreach (object o in items)
            {
                if (o is not Dictionary<string, object> c) continue;
                var clip = new RawRadioClip { Title = Jn.OptStr(c, "title"), Artist = Jn.OptStr(c, "artist"), Duration = Jn.Num(c, "duration", double.NaN) };
                if (Jn.Opt(c, "src") is List<object> src) { foreach (object v in src) if (v is string path) clip.Sources.Add(path); }
                else if (Jn.Opt(c, "src") is string one) clip.Sources.Add(one);
                list.Add(clip);
            }
            return list;
        }

        /// <summary>A clip's Resources path: Radio/ plus its first source without the extension.</summary>
        public static string ResourcePath(RadioClip clip)
        {
            if (clip == null || clip.Sources.Length == 0) return null;
            string src = clip.Sources[0];
            int dot = src.LastIndexOf('.');
            return "Radio/" + (dot > src.LastIndexOf('/') ? src.Substring(0, dot) : src);
        }
    }
}
