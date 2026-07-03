using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Incyde.Models;

namespace Incyde.Services
{
    public class CacheService
    {
        private const string CacheFolderName = ".incyde";
        private const string CoversSubfolderName = "covers";

        /// <summary>
        /// 获取或创建 .incyde 缓存文件夹
        /// </summary>
        public async Task<StorageFolder> GetCacheFolderAsync(StorageFolder parent)
        {
            return await parent.CreateFolderAsync(CacheFolderName, CreationCollisionOption.OpenIfExists);
        }

        /// <summary>
        /// 获取或创建 .incyde/covers 封面缓存子文件夹
        /// </summary>
        public async Task<StorageFolder> GetCoversFolderAsync(StorageFolder parent)
        {
            var incydeFolder = await GetCacheFolderAsync(parent);
            return await incydeFolder.CreateFolderAsync(CoversSubfolderName, CreationCollisionOption.OpenIfExists);
        }

        /// <summary>
        /// 构建缓存在 .incyde/covers/ 中的封面文件名
        /// </summary>
        public static string GetCoverCacheFileName(AudioFile audioFile)
        {
            return Path.GetFileNameWithoutExtension(audioFile.File.Name) + "_cover.jpg";
        }

        /// <summary>
        /// 检查 .incyde 缓存中是否存在封面文件。
        /// 搜索顺序：.incyde/covers/ → .incyde/（旧版）
        /// </summary>
        public async Task<bool> HasCachedCoverAsync(AudioFile audioFile)
        {
            return await GetCachedCoverFileAsync(audioFile) != null;
        }

        /// <summary>
        /// 获取缓存封面的文件引用。
        /// 搜索顺序：.incyde/covers/ → .incyde/（旧版）
        /// </summary>
        public async Task<StorageFile> GetCachedCoverFileAsync(AudioFile audioFile)
        {
            try
            {
                var parent = await audioFile.File.GetParentAsync();
                if (parent == null) return null;

                var cacheName = GetCoverCacheFileName(audioFile);

                // 1) 新版路径: .incyde/covers/{name}_cover.jpg
                var incydeItem = await parent.TryGetItemAsync(CacheFolderName);
                if (incydeItem is StorageFolder incydeFolder)
                {
                    var coversItem = await incydeFolder.TryGetItemAsync(CoversSubfolderName);
                    if (coversItem is StorageFolder coversFolder)
                    {
                        var coverItem = await coversFolder.TryGetItemAsync(cacheName);
                        if (coverItem is StorageFile coverFile)
                            return coverFile;
                    }

                    // 2) 旧版路径: .incyde/{name}_cover.jpg (直接放在 .incyde 根目录)
                    var legacyItem = await incydeFolder.TryGetItemAsync(cacheName);
                    if (legacyItem is StorageFile legacyFile)
                        return legacyFile;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 删除指定文件在 .incyde 中的缓存封面
        /// </summary>
        public async Task<bool> RemoveCachedCoverAsync(AudioFile audioFile)
        {
            try
            {
                var cached = await GetCachedCoverFileAsync(audioFile);
                if (cached != null)
                {
                    await cached.DeleteAsync();
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }
    }
}
