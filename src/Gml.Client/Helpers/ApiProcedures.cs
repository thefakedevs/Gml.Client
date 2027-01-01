using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reactive.Subjects;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DiscordRPC;
using Gml.Client.Helpers.Files;
using Gml.Client.Interfaces;
using Gml.Client.Models;
using Gml.Domains.Launcher;
using Gml.Dto.Files;
using Gml.Dto.Integration;
using Gml.Dto.Messages;
using Gml.Dto.Mods;
using Gml.Dto.News;
using Gml.Dto.Player;
using Gml.Dto.Profile;
using Gml.Dto.Texture;
using Gml.Dto.User;
using Gml.Web.Api.Domains.System;
using GmlCore.Interfaces.Storage;
using GmlCore.Interfaces.User;
using Newtonsoft.Json;
using Sentry;

namespace Gml.Client.Helpers;

public class ApiProcedures
{
    private readonly Dictionary<string, List<ProfileFileWatcher>> _fileWatchers = new();
    private readonly HttpClient _httpClient;
    private readonly ISubject<int> _loadedFilesCount = new Subject<int>();
    private readonly ISubject<int> _maxFileCount = new Subject<int>();
    private readonly OsType _osType;

    private readonly ISubject<int> _progressChanged = new Subject<int>();
    private readonly ISubject<long> _downloadedBytesDelta = new Subject<long>();
    private (DiscordRpcClient? Client, DiscordRpcReadDto? ClientInfo)? _discordRpcClient;
    private readonly object _progressLock = new();
    public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public ApiProcedures(HttpClient httpClient, OsType osType)
    {
        _httpClient = httpClient;
        _osType = osType;

        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"Gml.Launcher-Client-{nameof(GmlClientManager)}/1.0 " +
            $"(OS: {RuntimeInformation.OSDescription.Replace(";", ",")}; " +
            $"OSArchitecture: {RuntimeInformation.OSArchitecture}; " +
            $"ProcessArchitecture: {RuntimeInformation.ProcessArchitecture}; " +
            $"FrameworkDescription: {RuntimeInformation.FrameworkDescription.Replace(";", ",")}; " +
            $".NET: {Environment.Version.ToString(3)};)");
    }

    internal void SetStartupHost(Uri uri) => _httpClient.BaseAddress = uri;

    public IObservable<int> ProgressChanged => _progressChanged;
    public IObservable<int> MaxFileCount => _maxFileCount;
    public IObservable<int> LoadedFilesCount => _loadedFilesCount;
    public IObservable<long> DownloadedBytesDelta => _downloadedBytesDelta;
    internal event EventHandler<string>? FileAdded;

    public async Task SaveJsonResponse(string? content, string savePath, string filename = "response")
    {
        try
        {
            if (!Directory.Exists(savePath))
            {
                Directory.CreateDirectory(savePath);
            }
            await File.WriteAllTextAsync(Path.Combine(savePath, $"{filename}.json"), content).ConfigureAwait(false);
#if DEBUG
            Debug.WriteLine($"Successfully wrote response to {Path.Combine(savePath, $"{filename}.json")}");
#endif
        }
        catch (Exception ex)
        {
#if DEBUG
            Debug.WriteLine($"Failed to write to {filename}.json: {ex.Message}");
#endif
            SentrySdk.CaptureException(ex);
        }
    }

    [Obsolete("Use method with accessToken")]
    public Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles()
    {
        return GetProfiles(string.Empty);
    }

    public async Task<ResponseMessage<List<ProfileReadDto>>> GetProfiles(string accessToken, string savePath = null)
    {
#if DEBUG
        Debug.WriteLine("Calling GetProfiles()");
#endif
        Debug.Write("Load profiles: ");
        const int maxRetries = 3;

        for (int retryCount = 0; retryCount < maxRetries; retryCount++)
        {
            try
            {
                _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                var response = await _httpClient.GetAsync("/api/v1/profiles").ConfigureAwait(false);

                Debug.WriteLine(response.IsSuccessStatusCode ? "Success load" : "Failed load");

                if (!response.IsSuccessStatusCode)
                    return new ResponseMessage<List<ProfileReadDto>>();

                var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (savePath != null)
                {
                    await SaveJsonResponse(content, savePath, "profiles");
                }

                return JsonConvert.DeserializeObject<ResponseMessage<List<ProfileReadDto>>>(content)
                       ?? new ResponseMessage<List<ProfileReadDto>>();
            }
            catch (Exception ex) when (retryCount < maxRetries - 1)
            {
#if DEBUG
                Debug.WriteLine($"Exception on attempt {retryCount + 1}: {ex.Message}");
                SentrySdk.CaptureException(ex);
#endif
            }
        }

        throw new Exception("Failed to load profiles after maximum retry attempts.");
    }

    public async Task<ResponseMessage<ProfileReadInfoDto?>?> GetProfileInfo(ProfileCreateInfoDto profileCreateInfoDto,
        string savePath = null, CancellationToken cancellationToken = default)
    {
#if DEBUG
        Debug.WriteLine("Calling GetProfileInfo()");
#endif
        Debug.Write("Get profile info");
        var model = JsonConvert.SerializeObject(profileCreateInfoDto);

        var data = new StringContent(model, Encoding.UTF8, "application/json");

        using var clientMessage = new HttpRequestMessage
        {
            Content = data,
            RequestUri = new Uri(string.Concat(_httpClient.BaseAddress, "api/v1/profiles/info")),
            Method = HttpMethod.Post
        };

        clientMessage.Headers.Add("Authorization", profileCreateInfoDto.UserAccessToken);

        using var response = await _httpClient.SendAsync(clientMessage, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
#if DEBUG
            Debug.WriteLine("Unauthorized access when fetching profile info.");
#endif
            throw new GmlUnauthorizedException();
        }

        if (!response.IsSuccessStatusCode)
        {
#if DEBUG
            Debug.WriteLine("Failed to fetch profile info.");
#endif
            return null;
        }

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        if (savePath != null)
        {
            await SaveJsonResponse(content, savePath, "profileInfo");
        }

        Debug.Write("Profile loaded");

        var dto = JsonConvert.DeserializeObject<ResponseMessage<ProfileReadInfoDto?>>(content);
#if DEBUG
        Debug.WriteLine(dto != null ? "Profile info loaded successfully." : "Failed to deserialize profile info.");
#endif
        return dto;
    }

    public Task<Process> GetProcess(ProfileReadInfoDto profileDto, string installationDirectory, OsType osType, bool isOffline = false)
    {
#if DEBUG
        Debug.WriteLine("Calling GetProcess()");
#endif
        var process = GetStartProcess(profileDto, installationDirectory, osType, isOffline);
#if DEBUG
        Debug.WriteLine("Process created successfully.");
#endif
        return Task.FromResult(process);
    }

    private List<ProfileFileReadDto> GetAllowFiles(ProfileReadInfoDto profileDto)
    {
#if DEBUG
        Debug.WriteLine("Calling GetAllowFiles()");
#endif
        return profileDto.Files
            .Where(ManagedGameFileSecurity.IsManagedExecutable)
            .ToList();
    }

    private Process GetStartProcess(ProfileReadInfoDto profileDto, string installationDirectory, OsType osType, bool isOffline = false)
    {
#if DEBUG
        Debug.WriteLine("Calling GetStartProcess()");
#endif
        // var profilePath = installationDirectory + @"\clients\" + profileDto.ProfileName;
        var profilePath = SystemIoProcedures.ResolveInstallationPath(installationDirectory, profileDto.ReleativePath);

        Dictionary<string, string> parameters;

        if (!isOffline)
        {
            parameters = new Dictionary<string, string>
            {
                { "{localPath}", installationDirectory },
                { "{authEndpoint}", $"{_httpClient.BaseAddress.AbsoluteUri}api/v1/integrations/authlib/minecraft" }
            };
        }
        else
        {
            parameters = new Dictionary<string, string>
            {
                { " -javaagent:{localPath}/clients/1710/libraries/custom/authlib-injector-1.2.5-alpha-1.jar={authEndpoint}", string.Empty },
                { "{localPath}", installationDirectory },
            };
        }

        var template = profileDto.Arguments;
        foreach (var parameter in parameters)
            template = template.Replace(parameter.Key, parameter.Value, StringComparison.CurrentCultureIgnoreCase);

        var arguments = JavaLaunchSecurity.HardenArguments(template, installationDirectory, profilePath);

        var process = new Process();

        process.StartInfo = new ProcessStartInfo
        {
            FileName = SystemIoProcedures.NormalizePath(profileDto.JavaPath).Replace("{localPath}", installationDirectory),
            Arguments = arguments,
            WorkingDirectory = profilePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        JavaLaunchSecurity.HardenEnvironment(process.StartInfo, installationDirectory);

        if (!File.Exists(process.StartInfo.FileName))
        {
#if DEBUG
            Debug.WriteLine($"Java file not found: {process.StartInfo.FileName}");
#endif
            throw new FileNotFoundException("Java file not found", process.StartInfo.FileName);
        }

        try
        {
            InitializeFileWatchers(process, profileDto, GetAllowFiles(profileDto), profilePath, installationDirectory);
            ChangeProcessRules(process.StartInfo.FileName, osType);
        }
        catch
        {
            process.Dispose();
            throw;
        }
#if DEBUG
        Debug.WriteLine("Process start configuration initialized successfully.");
#endif
        return process;
    }

    private void ChangeProcessRules(string startInfoFileName, OsType profileDtoOsType)
    {
#if DEBUG
        Debug.WriteLine("Calling ChangeProcessRules()");
#endif
        switch (profileDtoOsType)
        {
            case OsType.Undefined:
                break;
            case OsType.Linux:
            case OsType.OsX:
                var chmodStartInfo = new ProcessStartInfo
                {
                    FileName = "/bin/chmod",
                    UseShellExecute = false
                };

                chmodStartInfo.ArgumentList.Add("+x");
                chmodStartInfo.ArgumentList.Add(startInfoFileName);
                Process.Start(chmodStartInfo)?.WaitForExit();
                break;
            case OsType.Windows:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(profileDtoOsType), profileDtoOsType, null);
        }
    }

    internal void DisposeWatchers()
    {
        foreach (var watcher in _fileWatchers.Values.SelectMany(list => list))
            watcher.Dispose();
        _fileWatchers.Clear();
    }

    private void InitializeFileWatchers(Process process,
        ProfileReadInfoDto profile,
        List<ProfileFileReadDto> allowFiles,
        string profilePath, string installationDirectory)
    {
#if DEBUG
        Debug.WriteLine("Calling InitializeFileWatchers()");
#endif
        if (_fileWatchers.TryGetValue(profile.ProfileName, out var watchers))
        {
            foreach (var fileWatcher in watchers)
            {
                fileWatcher.Dispose();
            }
        }

        var newWatchers = new List<ProfileFileWatcher>();
        _fileWatchers[profile.ProfileName] = newWatchers;
        process.Disposed += (_, _) =>
        {
            if (_fileWatchers.TryGetValue(profile.ProfileName, out var current) && current == newWatchers)
            {
                _fileWatchers.Remove(profile.ProfileName);
                foreach (var watcher in current) watcher.Dispose();
            }
        };
        var sharedDirectories = GetSharedLibraryDirectories(profile.Files, installationDirectory).ToList();
        var nativeDirectories = GetNativeFileDirectories(profile.Files, installationDirectory).Where(Directory.Exists).ToList();
        var mods = Path.Combine(profilePath, "mods");
        var libraries = Path.Combine(profilePath, "libraries");
        var custom = SystemIoProcedures.ResolveInstallationPath(installationDirectory, "shared data/libraries/custom");
        SystemIoProcedures.CheckWritePath(installationDirectory, mods);
        SystemIoProcedures.CheckWritePath(installationDirectory, libraries);

        AddWatcherIfDirectoryExists(
            newWatchers,
            mods,
            allowFiles,
            process,
            includeSubdirectories: true,
            createIfMissing: true);

        AddWatcherIfDirectoryExists(
            newWatchers,
            libraries,
            allowFiles,
            process,
            includeSubdirectories: true,
            createIfMissing: false);

        AddWatcherIfDirectoryExists(
            newWatchers,
            custom,
            allowFiles,
            process,
            includeSubdirectories: true,
            createIfMissing: false);

        foreach (var sharedLibraryDirectory in sharedDirectories)
        {
            AddWatcherIfDirectoryExists(
                newWatchers,
                sharedLibraryDirectory,
                allowFiles,
                process,
                includeSubdirectories: false,
                createIfMissing: false);
        }

        foreach (var nativeDirectory in nativeDirectories)
        {
            var nativeFiles = profile.Files
                .Where(file => NativeLibrarySecurity.IsNativeLibrary(file.Directory))
                .Where(file => NativeLibrarySecurity.IsPathInsideDirectory(
                    nativeDirectory,
                    SystemIoProcedures.ResolveInstallationPath(installationDirectory, file.Directory)))
                .ToList();

            AddWatcherIfDirectoryExists(
                newWatchers,
                nativeDirectory,
                nativeFiles,
                process,
                includeSubdirectories: false,
                createIfMissing: false);
        }

    }

    private void AddWatcherIfDirectoryExists(
        ICollection<ProfileFileWatcher> watchers,
        string directory,
        List<ProfileFileReadDto> allowFiles,
        Process process,
        bool includeSubdirectories,
        bool createIfMissing)
    {
        if (!Directory.Exists(directory))
        {
            if (!createIfMissing)
            {
                return;
            }

            Directory.CreateDirectory(directory);
        }

        if (watchers.Any(watcher => NativeLibrarySecurity.IsPathInsideDirectory(directory, watcher.Directory)))
        {
            return;
        }

        var fileWatcher = new ProfileFileWatcher(directory, allowFiles, process, includeSubdirectories: includeSubdirectories);
        fileWatcher.FileAdded += (sender, args) => FileAdded?.Invoke(sender, args);
        watchers.Add(fileWatcher);
    }

    private static IEnumerable<string> GetNativeFileDirectories(IEnumerable<ProfileFileReadDto> files, string installationDirectory)
    {
        return files
            .Where(file => NativeLibrarySecurity.IsNativeLibrary(file.Directory))
            .Select(file => Path.GetDirectoryName(
                SystemIoProcedures.ResolveInstallationPath(installationDirectory, file.Directory)))
            .Where(directory => !string.IsNullOrWhiteSpace(directory))
            .Select(directory => Path.GetFullPath(directory!))
            .Distinct(NativeLibrarySecurity.PathComparer);
    }

    private static IEnumerable<string> GetSharedLibraryDirectories(IEnumerable<ProfileFileReadDto> files, string installationDirectory)
    {
        return files
            .Where(ManagedGameFileSecurity.IsSharedLibraryFile)
            .Select(file => Path.GetDirectoryName(
                SystemIoProcedures.ResolveInstallationPath(installationDirectory, file.Directory)))
            .Where(directory => !string.IsNullOrWhiteSpace(directory))
            .Select(directory => Path.GetFullPath(directory!))
            .Distinct(NativeLibrarySecurity.PathComparer);
    }

    public static async Task<string> GetSentryLink(string hostUrl)
    {
#if DEBUG
        Debug.WriteLine("Calling GetSentryLink()");
#endif
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

            var request = await client
                .GetAsync($"{hostUrl}/api/v1/integrations/sentry/dsn")
                .ConfigureAwait(false);

            if (request.IsSuccessStatusCode)
            {
                var content = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                var url = JsonConvert.DeserializeObject<ResponseMessage<UrlServiceDto>>(content);
#if DEBUG
                Debug.WriteLine("Sentry link retrieved successfully.");
#endif
                return url?.Data?.Url ?? string.Empty;
            }
        }
        catch (Exception exception)
        {
#if DEBUG
            Debug.WriteLine($"Error while getting Sentry link: {exception.Message}");
#endif
            Console.WriteLine(exception);
        }

        return string.Empty;
    }

    public async Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> Auth(string accessToken)
    {
#if DEBUG
        Debug.WriteLine("Calling Auth(string accessToken)");
#endif
        var model = JsonConvert.SerializeObject(new BaseUserPassword
        {
            AccessToken = accessToken
        });

        var authUser = new AuthLauncherUser();

        var data = new StringContent(model, Encoding.UTF8, "application/json");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var response = await _httpClient.PostAsync("/api/v1/integrations/auth/checkToken", data, timeout.Token).ConfigureAwait(false);
        _httpClient.DefaultRequestHeaders.Remove("X-HWID");
        authUser.IsAuth = response.IsSuccessStatusCode;

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        var dto = JsonConvert.DeserializeObject<ResponseMessage<PlayerReadDto>>(content);

        if (response.IsSuccessStatusCode && dto != null)
        {
            authUser.Uuid = dto.Data!.Uuid;
            authUser.Name = dto.Data.Name;
            authUser.AccessToken = dto.Data!.AccessToken;
            authUser.Has2Fa = false; //dto.Data!.Has2Fa;
            authUser.ExpiredDate = dto.Data!.ExpiredDate;
            authUser.TextureUrl = dto.Data.TextureSkinUrl;

#if DEBUG
            Debug.WriteLine("Authentication (token) success.");
#endif
            return (authUser, string.Empty, Enumerable.Empty<string>());
        }

        if(dto is not null && dto.Message.Contains("2FA"))
        {
            authUser.Has2Fa = true;
        }

#if DEBUG
        Debug.WriteLine("Authentication (token) failed.");
#endif
        return (authUser, dto?.Message ?? string.Empty, dto?.Errors ?? []);
    }

    public async Task<(ILauncherUser User, string Message, IEnumerable<string> Details)> AuthWith2Fa(string login, string password,
        string hwid, string twoFactorCode)
    {
        var model = JsonConvert.SerializeObject(new BaseUserPassword
        {
            Login = login,
            Password = password,
            TwoFactorCode = twoFactorCode,
            AccessToken = string.Empty
        });

        var authUser = new AuthLauncherUser
        {
            Name = login
        };

        var data = new StringContent(model, Encoding.UTF8, "application/json");
        _httpClient.DefaultRequestHeaders.Add("X-HWID", hwid);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var response = await _httpClient.PostAsync("/api/v1/integrations/auth/signin", data, timeout.Token).ConfigureAwait(false);
        _httpClient.DefaultRequestHeaders.Remove("X-HWID");
        authUser.IsAuth = response.IsSuccessStatusCode;

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        var dto = JsonConvert.DeserializeObject<ResponseMessage<PlayerReadDto>>(content);

        if (response.IsSuccessStatusCode && dto?.Data != null)
        {
            authUser.Uuid = dto.Data.Uuid;
            authUser.Name = dto.Data.Name;
            authUser.AccessToken = dto.Data.AccessToken;
            authUser.Has2Fa = false;
            authUser.ExpiredDate = dto.Data.ExpiredDate;
            authUser.TextureUrl = dto.Data.TextureSkinUrl;

            return (authUser, string.Empty, []);
        }

        if(dto is not null && dto.Message.Contains("2FA"))
        {
            authUser.Has2Fa = true;
        }

        return (authUser, dto?.Message ?? string.Empty, dto?.Errors ?? []);
    }

    public async Task DownloadFiles(string installationDirectory, ProfileFileReadDto[] files, int loadFilesPartCount,
        CancellationToken cancellationToken = default, Action? verifying = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var throttler = new SemaphoreSlim(loadFilesPartCount, loadFilesPartCount);
        var finished = 0;
        lock (_progressLock)
        {
            _maxFileCount.OnNext(files.Length);
            _loadedFilesCount.OnNext(0);
            _progressChanged.OnNext(files.Length == 0 ? 100 : 0);
        }

        async Task DownloadOne(ProfileFileReadDto file)
        {
            await throttler.WaitAsync(cancellationToken);
            try
            {
                for (var attempt = 1; ; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await DownloadFile(installationDirectory, file, cancellationToken);
                        break;
                    }
                    catch (Exception ex) when (attempt < 3 && !cancellationToken.IsCancellationRequested &&
                        ex is HttpRequestException or OperationCanceledException or TimeoutException)
                    {
                        await Task.Delay(250 * attempt, cancellationToken);
                    }
                }

                lock (_progressLock)
                {
                    _loadedFilesCount.OnNext(++finished);
                    _progressChanged.OnNext((int)(finished * 100L / files.Length));
                }
            }
            finally
            {
                throttler.Release();
            }
        }

        await Task.WhenAll(files.Select(DownloadOne));
        cancellationToken.ThrowIfCancellationRequested();
        verifying?.Invoke();
    }

    internal async Task DownloadLauncher(LauncherRelease release, string target, IObserver<int> progress,
        CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        if (!release.HasDigest || _httpClient.BaseAddress?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Launcher downloads require HTTPS and SHA-256 metadata.");
        var url = $"{_httpClient.BaseAddress.AbsoluteUri}api/v1/file/{Uri.EscapeDataString(release.Guid)}";
        using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var size = response.Content.Headers.ContentLength.GetValueOrDefault();
        if (size <= 0) throw new InvalidDataException("Missing launcher download size.");

        using var stream = await response.Content.ReadAsStreamAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try
        {
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                var previous = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) > 0)
                {
                    if (output.Position + read > size) throw new InvalidDataException("Invalid launcher size.");
                    await output.WriteAsync(buffer, 0, read, timeout.Token);
                    var percent = (int)(output.Position * 100L / size);
                    if (percent > previous && percent < 100) progress.OnNext(percent);
                    previous = percent;
                }

                if (output.Length != size) throw new InvalidDataException("Incomplete launcher download.");
            }

            using var sha256 = System.Security.Cryptography.SHA256.Create();
            var digest = SystemHelper.CalculateFileHash(part, sha256, new byte[81920], timeout.Token);
            if (!digest.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Launcher update failed SHA-256 verification.");
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(part, target);
        }
        finally
        {
            File.Delete(part);
        }
    }

    private async Task DownloadFile(string root, ProfileFileReadDto file, CancellationToken token)
    {
        var path = SystemIoProcedures.ResolveInstallationPath(root, file.Directory);
        SystemIoProcedures.CheckWritePath(root, path);

        var optionalMod = IsOptionalMod(path);
        if (optionalMod)
        {
            SystemIoProcedures.CheckWritePath(root, path + ".disabled");
            using var algorithm = System.Security.Cryptography.SHA1.Create();
            var buffer = new byte[81920];
            var selection = OptionalMod.Select(path, candidate =>
                File.Exists(candidate) && new FileInfo(candidate).Length == file.Size &&
                SystemHelper.CalculateFileHash(candidate, algorithm, buffer, token)
                    .Equals(file.Hash, StringComparison.OrdinalIgnoreCase));
            if (selection.Valid) return;
            if (File.Exists(selection.Path))
                throw new InvalidDataException("An existing optional mod cannot be replaced.");
            path = selection.Path;
        }

        using var response = await _httpClient.GetAsync($"{_httpClient.BaseAddress!.AbsoluteUri}api/v1/file/{file.Hash}",
            HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var part = $"{path}.{Guid.NewGuid():N}.part";
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA1);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            await using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                while (true)
                {
                    timeout.CancelAfter(ReadTimeout);
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(buffer, 0, buffer.Length, timeout.Token);
                    }
                    catch (IOException ex) when (!token.IsCancellationRequested)
                    {
                        throw new HttpRequestException("Download stream interrupted.", ex);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        throw new TimeoutException("Download stalled.");
                    }
                    finally
                    {
                        timeout.CancelAfter(Timeout.Infinite);
                    }

                    if (read == 0) break;
                    if (output.Position + read > file.Size)
                        throw new InvalidDataException("Download exceeds manifest size.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer, 0, read, token);
                    lock (_progressLock)
                        _downloadedBytesDelta.OnNext(read);
                }

                var actual = BitConverter.ToString(hash.GetHashAndReset()).Replace("-", "");
                if (output.Length != file.Size || !actual.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Download verification failed for {Path.GetFileName(path)}.");
            }

            token.ThrowIfCancellationRequested();
            SystemIoProcedures.CheckWritePath(root, path);
            if (optionalMod && File.Exists(path))
                throw new InvalidDataException("An existing optional mod cannot be replaced.");
            if (File.Exists(path))
                File.Replace(part, path, null);
            else
                File.Move(part, path);
        }
        finally
        {
            File.Delete(part);
        }
    }

    public string ToggleOptionalMod(string localPath)
    {
        if (IsOptionalMod(localPath))
        {
            return $"{localPath}.disabled";
        }

        return localPath.Replace(".disabled", string.Empty);
    }

    public static bool IsOptionalMod(string localPath)
    {
        return localPath.EndsWith("-optional-mod.jar", StringComparison.OrdinalIgnoreCase);
    }

    public Task LoadDiscordRpc()
    {
#if DEBUG
        Debug.WriteLine("Calling LoadDiscordRpc");
#endif
        return GetDiscordRpcClient();
    }

    public async Task UpdateDiscordRpcState(string state)
    {
#if DEBUG
        Debug.WriteLine($"Updating Discord RPC State to: {state}");
#endif
        _discordRpcClient ??= await GetDiscordRpcClient();

        if (await GetDiscordClient() is { } discordClient)
        {
            _discordRpcClient?.Client?.SetPresence(new RichPresence
            {
                Timestamps = Timestamps.Now,
                Details = discordClient.Details,
                State = state,
                Assets = new Assets
                {
                    LargeImageKey = discordClient.LargeImageKey,
                    LargeImageText = discordClient.LargeImageText,
                    SmallImageKey = discordClient.SmallImageKey,
                    SmallImageText = discordClient.SmallImageText
                }
            });
#if DEBUG
            Debug.WriteLine("Discord RPC State updated successfully.");
#endif
        }
    }

    private async Task<(DiscordRpcClient? Client, DiscordRpcReadDto? ClientInfo)> GetDiscordRpcClient()
    {
#if DEBUG
        Debug.WriteLine("Fetching Discord RPC Client");
#endif
        if (_discordRpcClient?.Client is null)
        {
            var discordClient = await GetDiscordClient();

            if (discordClient is null || string.IsNullOrEmpty(discordClient.ClientId))
            {
#if DEBUG
                Debug.WriteLine("Failed to retrieve Discord client info or ClientId is empty.");
#endif
                return (null, null);
            }

            var client = new DiscordRpcClient(discordClient.ClientId);
            client.Initialize();

#if DEBUG
            Debug.WriteLine($"DiscordRPC is initialized: {client.IsInitialized}");
#endif
            return (client, discordClient);
        }

        return (null, null);
    }

    public async Task<DiscordRpcReadDto?> GetDiscordClient()
    {
#if DEBUG
        Debug.WriteLine("Calling GetDiscordClient");
#endif
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await _httpClient.GetAsync("/api/v1/integrations/discord", timeout.Token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
#if DEBUG
            Debug.WriteLine("Failed to retrieve Discord client");
#endif
            return null;
        }

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        var result = JsonConvert.DeserializeObject<ResponseMessage<DiscordRpcReadDto?>>(content);

#if DEBUG
        Debug.WriteLine("Discord client data retrieved successfully.");
#endif
        return result?.Data;
    }

    public async Task<IPlayerTexture?> GetTexturesByName(string userName)
    {
#if DEBUG
        Debug.WriteLine($"Calling GetTexturesByName for user: {userName}");
#endif
        var response = await _httpClient.GetAsync($"/api/v1/users/info/{userName}").ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
#if DEBUG
            Debug.WriteLine($"Failed to get textures for user: {userName}");
#endif
            return null;
        }

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        var result = JsonConvert.DeserializeObject<ResponseMessage<PlayerTextureDto?>>(content);

        if (result?.Data is not null)
            result.Data.FullSkinUrl = result.Data.ExternalTextureSkinUrl ??
                $"{_httpClient.BaseAddress.AbsoluteUri}api/v1/integrations/texture/skins/{result.Data.TextureSkinGuid}";

#if DEBUG
        Debug.WriteLine($"Textures for user {userName} retrieved successfully.");
#endif
        return result?.Data;
    }

    public async Task<ILauncherUser?> RefreshUserProfile(string accessToken)
    {
#if DEBUG
        Debug.WriteLine("Calling RefreshUserProfile");
#endif
        try
        {
            // Используем существующий метод Auth для получения актуальных данных
            var model = JsonConvert.SerializeObject(new BaseUserPassword
            {
                AccessToken = accessToken
            });

            var data = new StringContent(model, Encoding.UTF8, "application/json");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await _httpClient.PostAsync("/api/v1/integrations/auth/checkToken", data, timeout.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
#if DEBUG
                Debug.WriteLine("Failed to refresh user profile - auth check failed");
#endif
                return null;
            }

            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            var dto = JsonConvert.DeserializeObject<ResponseMessage<PlayerReadDto>>(content);

            if (dto?.Data == null)
            {
#if DEBUG
                Debug.WriteLine("Failed to refresh user profile - no data in response");
#endif
                return null;
            }

            var authUser = new AuthLauncherUser
            {
                Uuid = dto.Data.Uuid,
                Name = dto.Data.Name,
                AccessToken = dto.Data.AccessToken,
                Has2Fa = false,
                ExpiredDate = dto.Data.ExpiredDate,
                TextureUrl = dto.Data.TextureSkinUrl,
                IsAuth = true
            };

#if DEBUG
            Debug.WriteLine($"User profile refreshed successfully: {authUser.Name}");
#endif
            return authUser;
        }
        catch (Exception ex)
        {
#if DEBUG
            Debug.WriteLine($"Error refreshing user profile: {ex.Message}");
#endif
            return null;
        }
    }

    public async Task<IVersionFile?> GetActualVersion(OsType osType, Architecture osArch)
    {
#if DEBUG
        Debug.WriteLine("Calling GetActualVersion");
#endif
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var response = await _httpClient.GetAsync("/api/v1/launcher", timeout.Token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
#if DEBUG
            Debug.WriteLine("Failed to get the actual version");
#endif
            return null;
        }

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

        var result = JsonConvert.DeserializeObject<ResponseMessage<Dictionary<string, LauncherRelease?>?>>(content);

        if (result?.Data is null || result?.Data.Count == 0)
        {
#if DEBUG
            Debug.WriteLine("No version data available");
#endif
            return null;
        }

        var osName = GetOsName(osType, osArch);

#if DEBUG
        Debug.WriteLine("Actual version retrieved successfully.");
#endif
        return result!.Data.FirstOrDefault(c => c.Key == osName).Value;
    }

    private string GetOsName(OsType osType, Architecture osArch)
    {
#if DEBUG
        Debug.WriteLine($"Fetching OS name for type: {osType} and architecture: {osArch}");
#endif
        var versionBuilder = new StringBuilder();

        switch (osType)
        {
            case OsType.Undefined:
                throw new ArgumentOutOfRangeException(nameof(osType), osType, null);
            case OsType.Linux:
                versionBuilder.Append("linux");
                break;
            case OsType.OsX:
                versionBuilder.Append("osx");
                break;
            case OsType.Windows:
                versionBuilder.Append("win");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(osType), osType, null);
        }

        versionBuilder.Append('-');
        versionBuilder.Append(osArch.ToString().ToLower());

#if DEBUG
        Debug.WriteLine($"OS name determined: {versionBuilder}");
#endif
        return versionBuilder.ToString();
    }

    public async Task<ResponseMessage<List<ModsDetailsInfoDto>>> GetOptionalModsInfo(string accessToken)
    {
#if DEBUG
        Debug.WriteLine("Calling GetOptionalMods()");
#endif
        Debug.Write("Load profiles: ");
        if (_httpClient.DefaultRequestHeaders.TryGetValues("Authorization", out _))
            _httpClient.DefaultRequestHeaders.Remove("Authorization");

        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {accessToken}");

        var response = await _httpClient.GetAsync("/api/v1/mods/details").ConfigureAwait(false);

        Debug.WriteLine(response.IsSuccessStatusCode ? "Success load" : "Failed load");

        if (!response.IsSuccessStatusCode)
            return new ResponseMessage<List<ModsDetailsInfoDto>>();

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#if DEBUG
        Debug.WriteLine(response.IsSuccessStatusCode
            ? $"Mods loaded successfully"
            : "Failed to load profiles.");
#endif
        return JsonConvert.DeserializeObject<ResponseMessage<List<ModsDetailsInfoDto>>>(content)
               ?? new ResponseMessage<List<ModsDetailsInfoDto>>();
    }

    public async Task<ResponseMessage<List<ModReadDto>>> GetOptionalMods(string profileName, string accessToken)
    {
#if DEBUG
        Debug.WriteLine("Calling GetOptionalMods()");
#endif
        Debug.Write("Load profiles: ");
        if (_httpClient.DefaultRequestHeaders.TryGetValues("Authorization", out _))
            _httpClient.DefaultRequestHeaders.Remove("Authorization");

        _httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {accessToken}");

        var response = await _httpClient.GetAsync($"/api/v1/profiles/{profileName}/mods/optionals")
            .ConfigureAwait(false);

        Debug.WriteLine(response.IsSuccessStatusCode ? "Success load" : "Failed load");

        if (!response.IsSuccessStatusCode)
            return new ResponseMessage<List<ModReadDto>>();

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#if DEBUG
        Debug.WriteLine(response.IsSuccessStatusCode
            ? $"Mods loaded successfully"
            : "Failed to load profiles.");
#endif
        return JsonConvert.DeserializeObject<ResponseMessage<List<ModReadDto>>>(content)
               ?? new ResponseMessage<List<ModReadDto>>();
    }

    public string ToggleOptionalMod(string localPath, bool isEnabled)
    {
        return isEnabled ? localPath.Replace(".disabled", string.Empty) : $"{localPath}.disabled";
    }

    public async Task<ResponseMessage<List<NewsReadDto>>> GetNews()
    {
#if DEBUG
        Debug.WriteLine("Calling GetNews()");
#endif

        var response = await _httpClient.GetAsync($"/api/v1/integrations/news/list")
            .ConfigureAwait(false);

        Debug.WriteLine(response.IsSuccessStatusCode ? "Success load" : "Failed load");

        if (!response.IsSuccessStatusCode)
            return new ResponseMessage<List<NewsReadDto>>();

        var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
#if DEBUG
        Debug.WriteLine(response.IsSuccessStatusCode
            ? $"Mods loaded successfully"
            : "Failed to load profiles.");
#endif
        return JsonConvert.DeserializeObject<ResponseMessage<List<NewsReadDto>>>(content)
               ?? new ResponseMessage<List<NewsReadDto>>();
    }

    public static async Task<bool> CheckBackend(string hostUrl)
    {
#if DEBUG
        Debug.WriteLine("Calling CheckBackend()");
#endif
        using var client = new HttpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        try
        {
            using var response = await client.GetAsync(hostUrl, timeout.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return true;
            using var health = await client.GetAsync($"{hostUrl.TrimEnd('/')}/health", timeout.Token).ConfigureAwait(false);
            return health.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    public async Task<string?> ReadJsonResponse(string directory, string fileName = "response")
    {
        string path = Path.Combine(directory, $"{fileName}.json");
        if (!File.Exists(path))
        {
#if DEBUG
            Debug.WriteLine($"{fileName}.json file not found");
#endif
            return null;
        }
        string content = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        return content;
    }
}
