using UOAS.Application.Collaboration;
using UOAS.Application.Storage;
using UOAS.Contracts;

namespace UOAS.Backend.Endpoints;

public sealed class ArchiveImportStore(WorkspaceSettingsStore settings, TimeProvider clock)
{
    private static readonly TimeSpan IdleLifetime = TimeSpan.FromHours(1);
    private readonly object gate = new();
    private readonly Dictionary<Guid, Import> imports = [];

    private sealed record Import(string Session, string Owner, string Staging, ArchiveImportFile[] Files, DateTimeOffset Expiry);

    public ArchiveImportStarted Start(ArchiveImportRequest request, CollaborationSessions.Session session)
    {
        var files = ArchiveImport.Validate(request.Files);
        lock (gate)
        {
            string root = settings.ExportDirectory();
            Reap(root);
            string owner = session.Owner ?? session.Id;
            if (imports.Values.Any(import => import.Owner == owner))
                throw new InvalidOperationException("Cancel the active import before starting another.");
            if (imports.Count >= 4)
                throw new InvalidOperationException("Four imports are already in progress. Try again later.");

            var id = Guid.NewGuid();
            string stage = Path.Combine(root, ArchiveImport.StagingPrefix + id.ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                foreach (var file in files)
                    using (File.Create(Path.Combine(stage, file.Name))) { }
                imports.Add(id, new(session.Id, owner, stage, files, clock.GetUtcNow() + IdleLifetime));
                return new(id);
            }
            catch
            {
                Directory.Delete(stage, recursive: true);
                throw;
            }
        }
    }

    public void Append(Guid id, int fileIndex, long offset, byte[] chunk, CollaborationSessions.Session session)
    {
        lock (gate)
        {
            var import = Get(id, session);
            if ((uint)fileIndex >= import.Files.Length)
                throw new ArgumentException("Unknown MUL file in this import.");
            var file = import.Files[fileIndex];
            if (offset < 0 || offset > file.Bytes - chunk.Length)
                throw new ArgumentException("The chunk exceeds the declared file size.");

            using var stream = new FileStream(Path.Combine(import.Staging, file.Name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (stream.Length != offset)
                throw new InvalidOperationException("The chunk is out of sequence. Cancel and restart this import.");
            stream.Position = offset;
            try
            {
                stream.Write(chunk);
                stream.Flush();
            }
            catch
            {
                stream.SetLength(offset);
                throw;
            }
            Directory.SetLastWriteTimeUtc(import.Staging, clock.GetUtcNow().UtcDateTime);
            imports[id] = import with { Expiry = clock.GetUtcNow() + IdleLifetime };
        }
    }

    public ArchiveImportCompleted Finish(Guid id, CollaborationSessions.Session session)
    {
        lock (gate)
        {
            var import = Get(id, session);
            foreach (var file in import.Files)
                if (new FileInfo(Path.Combine(import.Staging, file.Name)).Length != file.Bytes)
                    throw new InvalidOperationException("Finish uploading every file before preparing the artifact.");

            string folder = $"import-{clock.GetUtcNow():yyyyMMdd-HHmmss}-{id:N}";
            Directory.Move(import.Staging, Path.Combine(Path.GetDirectoryName(import.Staging)!, folder));
            imports.Remove(id);
            return new(folder);
        }
    }

    public void Cancel(Guid id, CollaborationSessions.Session session)
    {
        lock (gate)
        {
            var import = Get(id, session);
            Directory.Delete(import.Staging, recursive: true);
            imports.Remove(id);
        }
    }

    private Import Get(Guid id, CollaborationSessions.Session session)
    {
        if (!imports.TryGetValue(id, out var import) || import.Session != session.Id || import.Expiry <= clock.GetUtcNow())
            throw new KeyNotFoundException("Import not found or expired.");
        return import;
    }

    private void Reap(string root)
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach (var item in imports.Where(item => item.Value.Expiry <= now).ToArray())
        {
            if (Directory.Exists(item.Value.Staging))
                Directory.Delete(item.Value.Staging, recursive: true);
            imports.Remove(item.Key);
        }

        foreach (string path in Directory.EnumerateDirectories(root, ArchiveImport.StagingPrefix + "*"))
        {
            string name = Path.GetFileName(path);
            if (Guid.TryParseExact(name[ArchiveImport.StagingPrefix.Length..], "N", out _) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 &&
                Directory.GetLastWriteTimeUtc(path) <= (now - IdleLifetime).UtcDateTime)
                Directory.Delete(path, recursive: true);
        }
    }
}
