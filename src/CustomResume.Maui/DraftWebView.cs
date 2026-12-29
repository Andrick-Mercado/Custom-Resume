using CustomResume.Library.Infrastructure.Drafts;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace CustomResume.Maui
{
    /// <summary>
    /// Shows pictures that the user added, which are in the app's data folder and not among its own files.
    /// They have the same path as on the published site, such as <c>images/me-1a2b3c4d.png</c>.
    /// </summary>
    public class DraftWebView : BlazorWebView
    {
        public override IFileProvider CreateFileProvider(string contentRootDir) =>
            new CompositeFileProvider(
                new DraftImages(Path.Combine(FileSystem.Current.AppDataDirectory, SiteDraft.ImagesFolder)),
                base.CreateFileProvider(contentRootDir));

        private class DraftImages : IFileProvider
        {
            private const string Prefix = SiteDraft.ImagesFolder + "/";
            private readonly PhysicalFileProvider _files;

            public DraftImages(string folder) => _files = new PhysicalFileProvider(Directory.CreateDirectory(folder).FullName);

            public IFileInfo GetFileInfo(string subpath)
            {
                var path = subpath.Replace('\\', '/').TrimStart('/');
                return path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
                    ? _files.GetFileInfo(path[Prefix.Length..])
                    : new NotFoundFileInfo(subpath);
            }

            public IDirectoryContents GetDirectoryContents(string subpath) => NotFoundDirectoryContents.Singleton;

            public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
        }
    }
}
