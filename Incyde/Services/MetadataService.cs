using System;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Incyde.Helpers;
using Incyde.Models;

namespace Incyde.Services
{
    public class MetadataService
    {
        private readonly FileNameParser _parser = new FileNameParser();

        public async Task PopulateAsync(AudioFile audioFile)
        {
            var props = await audioFile.File.Properties.GetMusicPropertiesAsync();

            if (!string.IsNullOrWhiteSpace(props.Title))
            {
                audioFile.Title = props.Title;
                audioFile.Artist = props.Artist;
                audioFile.Album = props.Album;
                audioFile.TrackNumber = (int)props.TrackNumber;
                audioFile.Duration = props.Duration;
                audioFile.Artists = FileNameParser.SplitArtists(props.Artist);
            }
            else
            {
                var parsed = _parser.Parse(audioFile.File.Name);
                audioFile.Title = parsed.Title;
                audioFile.Artist = parsed.Artist;
                audioFile.Artists = parsed.Artists;
                audioFile.TrackNumber = parsed.TrackNumber;
                audioFile.Duration = props.Duration;
            }
        }
    }
}
