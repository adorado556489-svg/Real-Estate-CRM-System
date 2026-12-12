#if WINDOWS
using System.Security.AccessControl;
using System.Security.Principal;
#endif

namespace RealEstate.desktop.Services;

/// <summary>
/// Manages short-lived local preview files (such as temporary decrypted PDFs) under
/// user-scoped LocalApplicationData storage, applies strict Windows NTFS ACLs and attributes,
/// tracks locked files across viewer handles, and cleans up orphaned previews on lifecycle events.
/// </summary>
public sealed class TemporaryPreviewFileManager : IDisposable
{
    private static readonly object RegistrySync = new();
    private static readonly HashSet<string> ActiveSessionDirectories = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PendingFileDeletions = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> PendingDirectoryDeletions = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _sync = new();
    private readonly List<string> _trackedFiles = [];
    private readonly Action<string> _directoryAclProtector;
    private readonly Action<string> _fileAclProtector;
    private bool _disposed;

    public static string DefaultPreviewRootDirectory
    {
        get
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                throw new InvalidOperationException(
                    "Unable to resolve the current user's LocalApplicationData folder for secure temporary preview storage.");
            }

            return Path.Combine(localAppData, "RealEstateCRM", "Previews");
        }
    }

    public string RootDirectory { get; }

    public string SessionDirectory { get; }

    public TemporaryPreviewFileManager()
        : this(DefaultPreviewRootDirectory, directoryAclProtector: null, fileAclProtector: null)
    {
    }

    internal TemporaryPreviewFileManager(
        string rootDirectory,
        Action<string>? directoryAclProtector = null,
        Action<string>? fileAclProtector = null)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Preview root directory must be specified.", nameof(rootDirectory));
        }

        RootDirectory = Path.GetFullPath(rootDirectory);
        SessionDirectory = Path.Combine(RootDirectory, Guid.NewGuid().ToString("N"));
        _directoryAclProtector = directoryAclProtector ?? ProtectDirectoryWithDefaultAcl;
        _fileAclProtector = fileAclProtector ?? ProtectFileWithDefaultAcl;

        lock (RegistrySync)
        {
            ActiveSessionDirectories.Add(SessionDirectory);
        }
    }

    public async Task<string> WritePreviewFileAsync(
        byte[] content,
        string? suggestedFileName,
        string? contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        ObjectDisposedException.ThrowIf(_disposed, this);

        EnsureProtectedDirectory(RootDirectory, _directoryAclProtector);
        EnsureProtectedDirectory(SessionDirectory, _directoryAclProtector);

        string safeFileName = BuildSafeFileName(suggestedFileName, contentType);
        string targetPath = EnsureUniquePath(SessionDirectory, safeFileName);
        bool wroteFile = false;

        try
        {
            await File.WriteAllBytesAsync(targetPath, content, cancellationToken);
            wroteFile = true;

            _fileAclProtector(targetPath);

            if (OperatingSystem.IsWindows())
            {
                FileAttributes existing = File.GetAttributes(targetPath);
                File.SetAttributes(targetPath, existing | FileAttributes.Temporary | FileAttributes.NotContentIndexed);
            }
        }
        catch (OperationCanceledException)
        {
            if (wroteFile)
            {
                TryDeleteOrTrackLockedFile(targetPath, SessionDirectory);
            }

            throw;
        }
        catch (Exception ex)
        {
            if (wroteFile)
            {
                TryDeleteOrTrackLockedFile(targetPath, SessionDirectory);
            }

            throw new InvalidOperationException(
                "Unable to protect temporary preview file with user-only filesystem permissions. Preview was aborted.",
                ex);
        }

        lock (_sync)
        {
            if (_disposed)
            {
                TryDeleteOrTrackLockedFile(targetPath, SessionDirectory);
                throw new ObjectDisposedException(nameof(TemporaryPreviewFileManager));
            }

            _trackedFiles.Add(targetPath);
        }

        return targetPath;
    }

    public void CleanupFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        lock (_sync)
        {
            TryDeleteOrTrackLockedFile(path, SessionDirectory);
            _trackedFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void CleanupAll()
    {
        lock (_sync)
        {
            var remaining = new List<string>();
            foreach (string path in _trackedFiles)
            {
                if (!TryDeleteOrTrackLockedFile(path, SessionDirectory))
                {
                    remaining.Add(path);
                }
            }

            _trackedFiles.Clear();
            _trackedFiles.AddRange(remaining);

            if (!IsSessionActive(SessionDirectory))
            {
                TryDeleteOrTrackSessionDirectory(SessionDirectory);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (RegistrySync)
        {
            ActiveSessionDirectories.Remove(SessionDirectory);
        }

        CleanupAll();
        RetryPendingCleanups();
    }

    public static int RetryPendingCleanups()
    {
        int removedCount = 0;

        List<string> candidateFiles;
        List<string> candidateDirs;
        lock (RegistrySync)
        {
            candidateFiles = [.. PendingFileDeletions];
            candidateDirs = [.. PendingDirectoryDeletions];
        }

        foreach (string filePath in candidateFiles)
        {
            string? parentDir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(parentDir) && IsSessionActive(parentDir))
            {
                continue;
            }

            if (TryDeleteFileImmediate(filePath))
            {
                removedCount++;
                lock (RegistrySync)
                {
                    PendingFileDeletions.Remove(filePath);
                }
            }
        }

        foreach (string dirPath in candidateDirs)
        {
            if (IsSessionActive(dirPath))
            {
                continue;
            }

            if (TryDeleteDirectoryImmediate(dirPath))
            {
                removedCount++;
                lock (RegistrySync)
                {
                    PendingDirectoryDeletions.Remove(dirPath);
                }
            }
        }

        return removedCount;
    }

    public static int CleanupStalePreviews(string? rootDirectoryOverride = null)
    {
        int removedCount = RetryPendingCleanups();

        string? root;
        try
        {
            root = string.IsNullOrWhiteSpace(rootDirectoryOverride)
                ? DefaultPreviewRootDirectory
                : Path.GetFullPath(rootDirectoryOverride);
        }
        catch (InvalidOperationException)
        {
            return removedCount;
        }

        if (!Directory.Exists(root))
        {
            return removedCount;
        }

        try
        {
            foreach (string sessionDir in Directory.EnumerateDirectories(root))
            {
                if (IsSessionActive(sessionDir))
                {
                    continue;
                }

                try
                {
                    foreach (string file in Directory.EnumerateFiles(sessionDir, "*", SearchOption.AllDirectories))
                    {
                        if (TryDeleteFileImmediate(file))
                        {
                            removedCount++;
                            lock (RegistrySync)
                            {
                                PendingFileDeletions.Remove(file);
                            }
                        }
                        else
                        {
                            lock (RegistrySync)
                            {
                                PendingFileDeletions.Add(file);
                                PendingDirectoryDeletions.Add(sessionDir);
                            }
                        }
                    }
                }
                catch (IOException)
                {
                    // Continue sweeping other preview folders if a subdirectory cannot be enumerated.
                }
                catch (UnauthorizedAccessException)
                {
                    // Continue sweeping other preview folders if access is denied on one item.
                }

                if (TryDeleteDirectoryImmediate(sessionDir))
                {
                    removedCount++;
                    lock (RegistrySync)
                    {
                        PendingDirectoryDeletions.Remove(sessionDir);
                    }
                }
                else if (Directory.Exists(sessionDir))
                {
                    lock (RegistrySync)
                    {
                        PendingDirectoryDeletions.Add(sessionDir);
                    }
                }
            }

            foreach (string strayFile in Directory.EnumerateFiles(root))
            {
                if (TryDeleteFileImmediate(strayFile))
                {
                    removedCount++;
                }
                else
                {
                    lock (RegistrySync)
                    {
                        PendingFileDeletions.Add(strayFile);
                    }
                }
            }
        }
        catch (IOException)
        {
            // Ignore transient IO failures during best-effort startup/shutdown sweep.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore permission issues during best-effort startup/shutdown sweep.
        }

        return removedCount;
    }

    public static void CleanupOnLogout()
    {
        RetryPendingCleanups();
        CleanupStalePreviews();
    }

    public static void CleanupOnApplicationExit()
    {
        RetryPendingCleanups();
        CleanupStalePreviews();
    }

    internal static bool IsPendingFileDeletion(string filePath)
    {
        lock (RegistrySync)
        {
            return PendingFileDeletions.Contains(filePath);
        }
    }

    internal static bool IsPendingDirectoryDeletion(string directoryPath)
    {
        lock (RegistrySync)
        {
            return PendingDirectoryDeletions.Contains(directoryPath);
        }
    }

    private static bool IsSessionActive(string sessionDirectory)
    {
        lock (RegistrySync)
        {
            return ActiveSessionDirectories.Contains(sessionDirectory);
        }
    }

    private static void EnsureProtectedDirectory(string directoryPath, Action<string> protector)
    {
        Directory.CreateDirectory(directoryPath);
        protector(directoryPath);
    }

    private static void ProtectDirectoryWithDefaultAcl(string directoryPath)
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is null)
        {
            throw new InvalidOperationException("Unable to determine current Windows user SID for directory ACL.");
        }

        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        var currentUserRule = new FileSystemAccessRule(
            identity.User,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow);

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var systemRule = new FileSystemAccessRule(
            systemSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow);

        security.SetAccessRule(currentUserRule);
        security.AddAccessRule(systemRule);

        new DirectoryInfo(directoryPath).SetAccessControl(security);
#else
        // Unit test project builds as net10.0 without WINDOWS defined; custom ACL protectors can be injected in tests.
        _ = directoryPath;
#endif
    }

    private static void ProtectFileWithDefaultAcl(string filePath)
    {
#if WINDOWS
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is null)
        {
            throw new InvalidOperationException("Unable to determine current Windows user SID for file ACL.");
        }

        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        var currentUserRule = new FileSystemAccessRule(
            identity.User,
            FileSystemRights.FullControl,
            AccessControlType.Allow);

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var systemRule = new FileSystemAccessRule(
            systemSid,
            FileSystemRights.FullControl,
            AccessControlType.Allow);

        security.SetAccessRule(currentUserRule);
        security.AddAccessRule(systemRule);

        new FileInfo(filePath).SetAccessControl(security);
#else
        // Unit test project builds as net10.0 without WINDOWS defined; custom ACL protectors can be injected in tests.
        _ = filePath;
#endif
    }

    internal static string BuildSafeFileName(string? suggestedFileName, string? contentType)
    {
        string raw = string.IsNullOrWhiteSpace(suggestedFileName)
            ? "document"
            : Path.GetFileName(suggestedFileName.Replace('\\', '/').Trim());

        char[] invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw
            .Select(ch => char.IsControl(ch) || invalidChars.Contains(ch) ? '_' : ch)
            .ToArray())
            .Trim('.', ' ');

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "document";
        }

        string ext = ResolveExtension(Path.GetExtension(cleaned), contentType);
        string stem = Path.GetFileNameWithoutExtension(cleaned);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "document";
        }

        if (stem.Length > 80)
        {
            stem = stem[..80];
        }

        return $"{stem}{ext}";
    }

    private static string ResolveExtension(string? currentExt, string? contentType)
    {
        string normalizedType = (contentType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedType.Contains("pdf", StringComparison.Ordinal))
        {
            return ".pdf";
        }

        if (normalizedType.Contains("png", StringComparison.Ordinal))
        {
            return ".png";
        }

        if (normalizedType.Contains("jpeg", StringComparison.Ordinal) ||
            normalizedType.Contains("jpg", StringComparison.Ordinal))
        {
            return ".jpg";
        }

        string ext = (currentExt ?? string.Empty).Trim().ToLowerInvariant();
        return ext switch
        {
            ".pdf" or ".png" or ".jpg" or ".jpeg" => ext,
            _ => ".bin",
        };
    }

    private static string EnsureUniquePath(string directory, string fileName)
    {
        string candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int i = 1; i < 1000; i++)
        {
            string numbered = Path.Combine(directory, $"{stem}_{i}{ext}");
            if (!File.Exists(numbered))
            {
                return numbered;
            }
        }

        return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static bool TryDeleteOrTrackLockedFile(string path, string sessionDirectory)
    {
        if (TryDeleteFileImmediate(path))
        {
            lock (RegistrySync)
            {
                PendingFileDeletions.Remove(path);
            }

            return true;
        }

        lock (RegistrySync)
        {
            PendingFileDeletions.Add(path);
            PendingDirectoryDeletions.Add(sessionDirectory);
        }

        return false;
    }

    private static void TryDeleteOrTrackSessionDirectory(string directory)
    {
        if (TryDeleteDirectoryImmediate(directory))
        {
            lock (RegistrySync)
            {
                PendingDirectoryDeletions.Remove(directory);
            }
        }
        else if (Directory.Exists(directory))
        {
            lock (RegistrySync)
            {
                PendingDirectoryDeletions.Add(directory);
            }
        }
    }

    private static bool TryDeleteFileImmediate(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return !File.Exists(path);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryDeleteDirectoryImmediate(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }

            return !Directory.Exists(directory);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
