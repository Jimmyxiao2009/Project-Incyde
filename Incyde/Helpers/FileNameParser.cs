using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Incyde.Helpers
{
    public class ParseRule
    {
        public string Name { get; set; }
        public Regex Pattern { get; set; }

        public ParseRule(string name, Regex pattern)
        {
            Name = name;
            Pattern = pattern;
        }
    }

    public class FileNameParser
    {
        private static readonly string[] ArtistSeparators = { "、", "/", "&", "feat.", "ft." };

        private static readonly List<ParseRule> BuiltInRules = new List<ParseRule>
        {
            new ParseRule("track. artist - title", new Regex(@"^(?<track>\d+)\.\s*(?<artist>.+?)\s*-\s*(?<title>.+)$")),
            new ParseRule("track. title",          new Regex(@"^(?<track>\d+)\.\s*(?<title>.+)$")),
            new ParseRule("artist - title",        new Regex(@"^(?<artist>.+?)\s*-\s*(?<title>.+)$")),
            new ParseRule("title - artist",        new Regex(@"^(?<title>.+?)\s*-\s*(?<artist>.+)$")),
            new ParseRule("title",                 new Regex(@"^(?<title>.+)$")),
        };

        private List<ParseRule> _rules;

        public FileNameParser()
        {
            _rules = new List<ParseRule>(BuiltInRules);
        }

        public void InsertRule(int index, string name, string regexPattern)
        {
            _rules.Insert(index, new ParseRule(name, new Regex(regexPattern)));
        }

        private static readonly Regex CopySuffix = new Regex(@"\s*-\s*副本(\s*\(\d+\))?$");

        public ParsedFileName Parse(string fileName)
        {
            var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName).Trim();
            nameWithoutExt = CopySuffix.Replace(nameWithoutExt, "");
            var result = new ParsedFileName { Title = nameWithoutExt };

            foreach (var rule in _rules)
            {
                var match = rule.Pattern.Match(nameWithoutExt);
                if (!match.Success) continue;

                var titleGroup = match.Groups["title"];
                var artistGroup = match.Groups["artist"];
                var trackGroup = match.Groups["track"];

                if (titleGroup.Success) result.Title = titleGroup.Value.Trim();
                if (artistGroup.Success)
                {
                    result.Artist = artistGroup.Value.Trim();
                    result.Artists = SplitArtists(result.Artist);
                }
                int track;
                if (trackGroup.Success && int.TryParse(trackGroup.Value, out track))
                    result.TrackNumber = track;

                break;
            }

            return result;
        }

        public static string[] SplitArtists(string artistField)
        {
            if (string.IsNullOrWhiteSpace(artistField)) return new string[0];

            var parts = new List<string> { artistField };
            foreach (var sep in ArtistSeparators)
            {
                parts = parts.SelectMany(p => p.Split(new[] { sep }, StringSplitOptions.RemoveEmptyEntries)).ToList();
            }
            return parts.Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        }
    }

    public class ParsedFileName
    {
        public string Title { get; set; }
        public string Artist { get; set; }
        public string[] Artists { get; set; }
        public int TrackNumber { get; set; }
    }
}
