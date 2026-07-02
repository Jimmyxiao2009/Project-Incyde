using System;
using System.Collections.Generic;
using Windows.Storage;

namespace Incyde.Models
{
    public class Library
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; }
        public string RootPath { get; set; }
        public string AccessToken { get; set; }
        public StorageFolder RootFolder { get; set; }
        public List<AudioFolder> Folders { get; set; } = new List<AudioFolder>();
        public List<AudioFile> RootFiles { get; set; } = new List<AudioFile>();
    }
}
