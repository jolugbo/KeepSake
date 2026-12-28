namespace KeepSake.API.Services;

/// <summary>Keeps proof files outside the public web folder. They are only served after an access check.</summary>
public sealed class ProofStorage(IWebHostEnvironment environment, IConfiguration configuration)
{
    private string Folder => configuration["ProofStorage:Path"] is { Length: > 0 } path
        ? Path.GetFullPath(path)
        : Path.Combine(environment.ContentRootPath, "App_Data", "proofs");

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        await using var target = new FileStream(Path.Combine(Folder, fileName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(target, cancellationToken);
        return fileName;
    }

    public Stream? Open(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)) return null;
        var path = Path.Combine(Folder, fileName);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true) : null;
    }
}
