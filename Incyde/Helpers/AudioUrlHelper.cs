using System;

namespace Incyde.Helpers
{
    /// <summary>
    /// 在线音频地址相关的小工具。集中处理“从 URL 猜扩展名”，
    /// 避免 StreamCacheService / DownloadService 各自维护一份逻辑而互相漂移。
    /// </summary>
    public static class AudioUrlHelper
    {
        private static readonly string[] KnownAudioExts =
            { ".mp3", ".flac", ".m4a", ".aac", ".wav", ".ogg", ".wma" };

        /// <summary>
        /// 从 URL 路径猜测音频扩展名（忽略 query）。仅认常见音频格式，否则默认 .mp3。
        /// </summary>
        public static string GuessExt(string url)
        {
            try
            {
                if (string.IsNullOrEmpty(url)) return ".mp3";
                int q = url.IndexOf('?');
                string clean = q >= 0 ? url.Substring(0, q) : url;
                int dot = clean.LastIndexOf('.');
                if (dot >= 0)
                {
                    string ext = clean.Substring(dot).ToLowerInvariant();
                    foreach (var known in KnownAudioExts)
                        if (ext == known) return ext;
                }
            }
            catch { }
            return ".mp3";
        }
    }
}
