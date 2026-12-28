namespace KeepSake.API.Services;

public sealed class LocalPhotoStorage(IWebHostEnvironment environment, IConfiguration configuration)
{
    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken)
    {
        var root = configuration["PhotoStorage:Path"];
        var directory = string.IsNullOrWhiteSpace(root)
            ? Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "event-photos")
            : Path.GetFullPath(root);
        Directory.CreateDirectory(directory);

        var fileName = $"{Guid.NewGuid():N}{extension}";
        var path = Path.Combine(directory, fileName);
        await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(target, cancellationToken);

        return string.IsNullOrWhiteSpace(root)
            ? $"/event-photos/{fileName}"
            : $"/api/v1/photos/files/{fileName}";
    }

    public async Task<Stream?> OpenAsync(string fileName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName))
            return null;

        var root = configuration["PhotoStorage:Path"];
        var directory = string.IsNullOrWhiteSpace(root)
            ? Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "event-photos")
            : Path.GetFullPath(root);
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path)) return null;
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
    }
}
