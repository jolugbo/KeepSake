namespace KeepSake.API.Services;

/// <summary>Keeps owners' photos and designers' edits outside the public web folder. They are only served after an access check.</summary>
public sealed class PrivatePhotoStorage(IWebHostEnvironment environment, IConfiguration configuration)
{
    private string Folder => configuration["PrivatePhotoStorage:Path"] is { Length: > 0 } path
        ? Path.GetFullPath(path)
        : Path.Combine(environment.ContentRootPath, "App_Data", "photos");

    public async Task<string> SaveAsync(IFormFile file, string extension, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        await using var target = new FileStream(Path.Combine(Folder, fileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await file.CopyToAsync(target, cancellationToken);
        return fileName;
    }

    public Stream? Open(string? fileName) => Find(fileName) is { } path
        ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, true)
        : null;

    public void Delete(params string?[] fileNames)
    {
        foreach (var fileName in fileNames)
            if (Find(fileName) is { } path)
                try { File.Delete(path); }
                catch (IOException) { /* Still open elsewhere. An unused file left behind does no harm. */ }
    }

    private string? Find(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)) return null;
        var path = Path.Combine(Folder, fileName);
        return File.Exists(path) ? path : null;
    }
}
