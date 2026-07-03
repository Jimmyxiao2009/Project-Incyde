using System;
using System.Collections.Generic;

namespace Incyde.Models
{
    public class Playlist
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public List<PlaylistTrack> Tracks { get; set; } = new List<PlaylistTrack>();
    }

    public class PlaylistTrack
    {
        public string FilePath { get; set; } = "";
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Album { get; set; } = "";
    }
}
