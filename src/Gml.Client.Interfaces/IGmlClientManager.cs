using System.Diagnostics;
using System.Runtime.InteropServices;
using Gml.Dto.Files;
using Gml.Dto.Messages;
using Gml.Dto.Mods;
using Gml.Dto.News;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;
using GmlCore.Interfaces.Storage;
using GmlCore.Interfaces.User;

namespace Gml.Client.Interfaces;

public interface IGmlClientManager : IDisposable
{
    IObservable<int> ProgressChanged { get; }
    IObservable<bool> ProfilesChanges { get; }
    public string ProjectName { get; }
    IObservable<int> MaxFileCount { get; }
    IObservable<int> LoadedFilesCount { get; }
    IObservable<long> DownloadedBytesDelta { get; }
    string InstallationDirectory { get; }
    bool SkipUpdate { get; set; }
    Uri HostUri { get; set; }
    IGameLoader Gameloader { get; }
    Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles();
    Task<ResponseMessage<List<ModsDetailsInfoDto>>> GetOptionalModsInfo(string accessToken);
    Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles(string accessToken);
    Task<ResponseMessage<List<ProfileReadDto>>> GetOfflineProfiles();
    Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfo(ProfileCreateInfoDto profileDto,
        CancellationToken cancellationToken = default);
    Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfoOffline(ProfileCreateInfoDto profileDto);
    public Task<Process> GetProcess(ProfileReadInfoDto profileDto, OsType osType, bool isOffline = false,
        CancellationToken cancellationToken = default, Action<LaunchStage>? stage = null);
    Task ValidateClientIntegrity(ProfileReadInfoDto profileInfo, CancellationToken cancellationToken = default);
    Task DownloadNotInstalledFiles(ProfileReadInfoDto profileInfo, CancellationToken cancellationToken,
        Action<LaunchStage>? stage = null);
    Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> Auth(string login, string password, string hwid);
    Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> Auth(string accessToken);
    Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> AuthWith2Fa(string login, string password, string hwid, string twoFactorCode);

    Task ClearFiles(ProfileReadInfoDto profile);
    Task LoadDiscordRpc();
    Task UpdateDiscordRpcState(string state);
    Task<IVersionFile?> GetActualVersion(OsType osType, Architecture osArch);

    Task UpdateCurrentLauncher((IVersionFile? ActualVersion, bool IsActuallVersion) versionInfo, OsType osType,
        string originalFileName, CancellationToken cancellationToken = default);

    Task OpenServerConnection(ILauncherUser launcherUser);
    void ChangeInstallationFolder(string installationDirectory);
    Task<IPlayerTexture?> GetTexturesByName(string userName);
    Task<ILauncherUser?> RefreshUserProfile(string accessToken);
    Task<ResponseMessage<List<ModReadDto>>> GetOptionalMods(string profileName, string accessToken);
    bool ToggleOptionalMod(string path, bool isEnebled, ProfileFileReadDto? expectedFile = null);

    Task DownloadFiles(ProfileFileReadDto[] profileInfo,
        CancellationToken cancellationToken = default);

    Task<ResponseMessage<List<NewsReadDto>>> GetNews();
}
