using System;
using System.Collections.Generic;
using Gml.Client.Extensions;
using Gml.Client.Helpers;
using Gml.Web.Api.Domains.System;
using GmlCore.Interfaces.Storage;
using GmlCore.Interfaces.User;
using Newtonsoft.Json;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reactive.Subjects;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Gml.Client.Helpers.Files;
using Gml.Client.Interfaces;
using Gml.Dto.Files;
using Gml.Dto.Messages;
using Gml.Dto.Mods;
using Gml.Dto.News;
using Gml.Dto.Profile;
using Gml.Dto.Servers;
using Sentry;

namespace Gml.Client;

public class GmlClientManager : IGmlClientManager
{
    private readonly ApiProcedures _apiProcedures;
    private readonly ISubject<int> _loadedFilesCount = new Subject<int>();
    private readonly ISubject<int> _maxFileCount = new Subject<int>();
    private readonly OsType _osType;
    private readonly ISubject<bool> _profilesChanged = new Subject<bool>();
    private readonly ISubject<int> _progressChanged = new Subject<int>();
    private readonly string _offlineProfilesDirectory;

    private SignalRConnect? _launchBackendConnection;
    private IDisposable? _profilesChangedEvent;
    private SystemIoProcedures _systemProcedures;

    public GmlClientManager(string installationDirectory, string gateWay, IGameLoader gameLoader, string projectName,
        OsType osType)
    {
        InstallationDirectory = installationDirectory;
        Gameloader = gameLoader;
        Gameloader.Manager = this;
        HostUri = new Uri(gateWay);

        _osType = osType;
        _systemProcedures = new SystemIoProcedures(installationDirectory, osType);
        _offlineProfilesDirectory = Path.Combine(InstallationDirectory, "offline-mode");
        _apiProcedures = new ApiProcedures(new HttpClient
        {
            BaseAddress = HostUri
        }, osType);

        _apiProcedures.ProgressChanged.Subscribe(_progressChanged);
        _apiProcedures.LoadedFilesCount.Subscribe(_loadedFilesCount);
        _apiProcedures.MaxFileCount.Subscribe(_maxFileCount);

        ProjectName = projectName;

    }

    public Uri HostUri { get; set; }
    public IGameLoader Gameloader { get; }

    IObservable<int> IGmlClientManager.ProgressChanged => _progressChanged;
    public IObservable<bool> ProfilesChanges => _profilesChanged;
    public IObservable<int> MaxFileCount => _maxFileCount;
    public IObservable<int> LoadedFilesCount => _loadedFilesCount;
    public IObservable<long> DownloadedBytesDelta => _apiProcedures.DownloadedBytesDelta;

    public string ProjectName { get; }
    public string InstallationDirectory { get; private set; }

    public bool SkipUpdate { get; set; }

    [Obsolete("Use method with accessToken")]
    public Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles()
    {
        return _apiProcedures.GetProfiles();
    }

    public Task<ResponseMessage<List<ModsDetailsInfoDto>>> GetOptionalModsInfo(string accessToken)
    {
        return _apiProcedures.GetOptionalModsInfo(accessToken);
    }

    public Task<ResponseMessage<List<NewsReadDto>>> GetNews()
    {
        return _apiProcedures.GetNews();
    }

    public Task<ResponseMessage<List<ModReadDto>>> GetOptionalMods(string profileName, string accessToken)
    {
        return _apiProcedures.GetOptionalMods(profileName, accessToken);
    }

    public bool ToggleOptionalMod(string path, bool isEnebled, ProfileFileReadDto? expectedFile = null)
    {
        try
        {
            var sourceIsDisabled = path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            var enabledPath = sourceIsDisabled
                ? path.Substring(0, path.Length - ".disabled".Length)
                : path;
            if (!ApiProcedures.IsOptionalMod(enabledPath) || isEnebled != sourceIsDisabled ||
                !NativeLibrarySecurity.IsPathInsideRoot(InstallationDirectory, enabledPath))
                return false;
            SystemIoProcedures.CheckWritePath(InstallationDirectory, path);

            if (isEnebled)
            {
                if (expectedFile is null) return false;
                var expectedPath = Path.GetFullPath(SystemIoProcedures.ResolveInstallationPath(
                        InstallationDirectory, expectedFile.Directory))
                    .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                var localEnabledPath = Path.GetFullPath(enabledPath)
                    .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                if (!NativeLibrarySecurity.PathComparer.Equals(expectedPath, localEnabledPath) ||
                    !string.Equals(expectedFile.Name, Path.GetFileName(enabledPath), StringComparison.OrdinalIgnoreCase))
                    return false;
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != expectedFile.Size) return false;
                using var algorithm = SHA1.Create();
                var hash = SystemHelper.CalculateFileHash(path, algorithm);
                if (!hash.Equals(expectedFile.Hash, StringComparison.OrdinalIgnoreCase)) return false;
            }

            var newFileName = _apiProcedures.ToggleOptionalMod(path, isEnebled);
            if (File.Exists(newFileName)) return false;
            SystemIoProcedures.CheckWritePath(InstallationDirectory, newFileName);
            File.Move(path, newFileName);
        }
        catch
        {
            return false;
        }

        return true;
    }

    public Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles(string accessToken)
    {
        return _apiProcedures.GetProfiles(accessToken, _offlineProfilesDirectory);
    }

    public async Task<ResponseMessage<List<ProfileReadDto>>> GetOfflineProfiles()
    {
#if DEBUG
        Debug.WriteLine("Calling GetProfilesOffline()");
#endif
        try
        {
            string? content = await _apiProcedures.ReadJsonResponse(_offlineProfilesDirectory, "profiles");

            if (content == null) { return new ResponseMessage<List<ProfileReadDto>>(); }

            var result = JsonConvert.DeserializeObject<ResponseMessage<List<ProfileReadDto>>>(content);

            if (result?.Data != null)
            {
                foreach (var profile in result.Data)
                {
                    profile.Background = null;
                    profile.State = GmlCore.Interfaces.Enums.ProfileState.Created;
                    profile.Servers = new List<ServerReadDto>();
                }
            }

            return result ?? new ResponseMessage<List<ProfileReadDto>>();
        }
        catch (Exception ex)
        {
#if DEBUG
            Debug.WriteLine($"Error reading or deserializing json: {ex.Message}");
            SentrySdk.CaptureException(ex);
#endif
            return new ResponseMessage<List<ProfileReadDto>>();
        }
    }

    public Task LoadDiscordRpc()
    {
        return _apiProcedures.LoadDiscordRpc();
    }

    public Task UpdateDiscordRpcState(string state)
    {
        return _apiProcedures.UpdateDiscordRpcState(state);
    }

    public Task<IVersionFile?> GetActualVersion(OsType osType, Architecture osArch)
    {
        return _apiProcedures.GetActualVersion(osType, osArch);
    }

    public async Task UpdateCurrentLauncher(
        (IVersionFile? ActualVersion, bool IsActuallVersion) versionInfo,
        OsType osType, string originalFileName, CancellationToken cancellationToken = default)
    {
        var version = versionInfo.ActualVersion ?? throw new ArgumentException(nameof(versionInfo));
        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.Combine(Path.GetTempPath(), "GmlUpdate-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(directory, Path.GetFileName(originalFileName));
        _progressChanged.OnNext(0);
        if (version is not LauncherRelease release || !release.HasDigest)
            throw new InvalidDataException("Launcher update blocked: missing SHA-256 metadata.");
        await _apiProcedures.DownloadLauncher(release, target, _progressChanged, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _progressChanged.OnNext(100);
        LauncherUpdater.FileReplaceAndRestart(osType, target, originalFileName);
    }

    public Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfo(ProfileCreateInfoDto profileDto,
        CancellationToken cancellationToken = default)
    {
        return _apiProcedures.GetProfileInfo(profileDto, Path.Combine(_offlineProfilesDirectory, $"{profileDto.ProfileName}"), cancellationToken);
    }

    public async Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfoOffline(ProfileCreateInfoDto profileDto)
    {
#if DEBUG
        Debug.WriteLine("Calling GetProfileInfoOffline()");
#endif
        try
        {
            string? content = await _apiProcedures.ReadJsonResponse(Path.Combine(_offlineProfilesDirectory, $"{profileDto.ProfileName}"), "profileInfo");

            if (content == null) { return new ResponseMessage<ProfileReadInfoDto?>(); }

            var dto = JsonConvert.DeserializeObject<ResponseMessage<ProfileReadInfoDto?>>(content);

            if (dto?.Data != null)
            {
                dto.Data.Background = null;
                dto.Data.State = GmlCore.Interfaces.Enums.ProfileState.Created;
            }

            return dto;
        }
        catch (Exception ex)
        {
#if DEBUG
            Debug.WriteLine($"Error reading or deserializing json: {ex.Message}");
            SentrySdk.CaptureException(ex);
#endif
            return new ResponseMessage<ProfileReadInfoDto?>();
        }
    }

    public async Task<Process> GetProcess(ProfileReadInfoDto profileDto, OsType osType, bool isOffline = false,
        CancellationToken cancellationToken = default, Action<LaunchStage>? stage = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        stage?.Invoke(LaunchStage.CreatingProcess);
        var process = await _apiProcedures.GetProcess(profileDto, InstallationDirectory, osType, isOffline);
        try
        {
            // Watchers are active before the final scan. Never reuse the pre-update hashes.
            stage?.Invoke(LaunchStage.FinalIntegrityCheck);
            await ValidateClientIntegrity(profileDto, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return process;
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    public Task ValidateClientIntegrity(ProfileReadInfoDto profileInfo, CancellationToken cancellationToken = default)
    {
        return EnsureManagedClientFilesAreCurrent(profileInfo, cancellationToken);
    }

    public async Task DownloadNotInstalledFiles(ProfileReadInfoDto profileInfo,
        CancellationToken cancellationToken = default, Action<LaunchStage>? stage = null)
    {
        stage?.Invoke(LaunchStage.ValidatingBeforeUpdate);
        var validateResult = await _systemProcedures.ValidateFilesAsync(profileInfo, InstallationDirectory, cancellationToken,
            progress: stage is null ? null : ReportValidationProgress);

        cancellationToken.ThrowIfCancellationRequested();
        stage?.Invoke(LaunchStage.Cleaning);
        const int maxAutomaticRemovals = 50;
        var profileRoot = SystemIoProcedures.ResolveInstallationPath(InstallationDirectory, profileInfo.ReleativePath)
            .TrimEnd(Path.DirectorySeparatorChar);
        var gameRoot = Path.GetFullPath(Path.Combine(InstallationDirectory, "game data"));
        if (validateResult.ToDelete.Length > maxAutomaticRemovals ||
            validateResult.ToDelete.Any(file =>
                !ManagedGameFileSecurity.IsManagedExecutable(file) ||
                !NativeLibrarySecurity.PathComparer.Equals(Path.GetDirectoryName(profileRoot), gameRoot) ||
                !NativeLibrarySecurity.IsPathInsideDirectory(profileRoot,
                    Path.Combine(InstallationDirectory, SystemIoProcedures.NormalizePath(file.Directory)))))
            throw new FileLoadException($"Unsafe cleanup blocked ({validateResult.ToDelete.Length} executable files).");

        foreach (var file in validateResult.ToDelete)
            SystemIoProcedures.CheckWritePath(InstallationDirectory,
                SystemIoProcedures.ResolveInstallationPath(InstallationDirectory, file.Directory));

        var lockedFiles = await _systemProcedures.QuarantineFiles(InstallationDirectory, validateResult.ToDelete, cancellationToken);
        if (lockedFiles.Count > 0)
        {
            // Launch must not continue while unverified/locked executables remain on disk.
            throw new LockedGameFileException(lockedFiles);
        }
        cancellationToken.ThrowIfCancellationRequested();
        stage?.Invoke(LaunchStage.Downloading);
        // Optional mods are downloaded only after an explicit action on the mods page.
        var filesToDownload = validateResult.ToUpdate
            .Where(file => !ApiProcedures.IsOptionalMod(file.Directory))
            .ToArray();
        await _apiProcedures.DownloadFiles(InstallationDirectory, filesToDownload, 60, cancellationToken,
            () => stage?.Invoke(LaunchStage.VerifyingDownload));
    }

    private void ReportValidationProgress(int loaded, int total)
    {
        _maxFileCount.OnNext(total);
        _loadedFilesCount.OnNext(loaded);
        _progressChanged.OnNext(total == 0 ? 100 : (int)(loaded * 100L / total));
    }

    private async Task EnsureManagedClientFilesAreCurrent(ProfileReadInfoDto profileInfo, CancellationToken cancellationToken)
    {
        var validateResult = await _systemProcedures.ValidateFilesAsync(profileInfo, InstallationDirectory, cancellationToken,
            managedOnly: true);
        cancellationToken.ThrowIfCancellationRequested();
        var integrityViolations = validateResult.ToUpdate
            .Concat(validateResult.ToDelete)
            .Where(ManagedGameFileSecurity.IsManagedExecutable)
            .Select(file => file.Directory)
            .Distinct(NativeLibrarySecurity.PathComparer)
            .ToArray();

        if (integrityViolations.Length == 0)
        {
            return;
        }

        throw new FileLoadException(
            $"Client executable files changed before launch: {string.Join(Environment.NewLine, integrityViolations)}");
    }

    private Task ValidateFilesBeforeInstall(ProfileReadInfoDto profileInfo)
    {
        var updateFiles = _systemProcedures.FindErroneousFiles(profileInfo, InstallationDirectory);

        if (updateFiles.Any())
        {
            SentrySdk.CaptureException(new FileLoadException($"Files not found: {string.Join(Environment.NewLine, updateFiles.Select(c => c.Directory))}"));
        }

        return Task.CompletedTask;
    }

    public async Task DownloadFiles(ProfileFileReadDto[] profileInfo,
        CancellationToken cancellationToken = default)
    {
        await _apiProcedures.DownloadFiles(InstallationDirectory, profileInfo.ToArray(), 60, cancellationToken);
    }

    public Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> Auth(string login, string password,
        string hwid)
    {
        return AuthWith2Fa(login, password, hwid, string.Empty);
    }

    public async Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> AuthWith2Fa(string login, string password,
        string hwid, string twoFactorCode)
    {
        var user = await _apiProcedures.AuthWith2Fa(login, password, hwid, twoFactorCode);

        if (user.User?.IsAuth == true)
        {
            if (_launchBackendConnection?.DisposeAsync().AsTask() is { } task) await task;
            await OpenServerConnection(user.User);
        }

        return user;
    }

    public Task<IPlayerTexture?> GetTexturesByName(string userName)
    {
        return _apiProcedures.GetTexturesByName(userName);
    }

    public Task<ILauncherUser?> RefreshUserProfile(string accessToken)
    {
        return _apiProcedures.RefreshUserProfile(accessToken);
    }

    public async Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> Auth(string accessToken)
    {
        var user = await _apiProcedures.Auth(accessToken);

        if (user.User?.IsAuth != true)
            return user;

        if (_launchBackendConnection?.DisposeAsync().AsTask() is { } task) await task;

        await OpenServerConnection(user.User);

        return user;
    }

    public async Task OpenServerConnection(ILauncherUser launcherUser)
    {
        _profilesChangedEvent?.Dispose();
        if (_launchBackendConnection is not null)
        {
            await _launchBackendConnection.DisposeAsync();
            _profilesChangedEvent?.Dispose();
            _profilesChangedEvent = null;
        }

        _launchBackendConnection = new SignalRConnect(new Uri(HostUri, "/ws/launcher").AbsoluteUri, launcherUser);
        _profilesChangedEvent ??= _launchBackendConnection.ProfilesChanges.Subscribe(_profilesChanged);
        await _launchBackendConnection.BuildAndConnect();
    }

    public void ChangeInstallationFolder(string installationDirectory)
    {
        InstallationDirectory = installationDirectory;
        _systemProcedures = new SystemIoProcedures(installationDirectory, _osType);
    }

    public Task ClearFiles(ProfileReadInfoDto profile)
    {
        return _systemProcedures.RemoveFiles(profile);
    }

    void IDisposable.Dispose()
    {
        _apiProcedures.DisposeWatchers();
        _launchBackendConnection?.Dispose();
        _profilesChangedEvent?.Dispose();
    }

    public event EventHandler<ProgressChangedEventArgs>? ProgressChanged;

    [DllImport("libc")]
    private static extern int Kill(int pid, int sig);

    private async void UpdateInfo(long _)
    {
        if (_launchBackendConnection is not null) await _launchBackendConnection!.UpdateInfo();
    }

    public static Task<string> GetSentryLink(string hostUrl)
    {
        return ApiProcedures.GetSentryLink(hostUrl);
    }

    public static async Task<string> GetSentryLinkAsync(string hostUrl)
    {
        return await ApiProcedures.GetSentryLink(hostUrl);
    }

    public static Task<bool> CheckApiAsync(string hostUrl)
    {
        return ApiProcedures.CheckBackend(hostUrl);
    }

    // Called by the splash screen before the first authenticated API request.
    public async Task<bool> SelectBackendAsync(string secondary)
    {
        if (await CheckApiAsync(HostUri.AbsoluteUri).ConfigureAwait(false)) return true;
        if (!Uri.TryCreate(secondary, UriKind.Absolute, out var fallback) || fallback == HostUri ||
            !await CheckApiAsync(fallback.AbsoluteUri).ConfigureAwait(false)) return false;
        _apiProcedures.SetStartupHost(fallback);
        HostUri = fallback;
        return true;
    }
}
