sealed class TemporaryStorage : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("nservicebus-learning-trimmed-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
