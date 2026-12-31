using System.Diagnostics;
using Gml.Client.Interfaces;
using Gml.Dto.Messages;
using Gml.Dto.Profile;

namespace Gml.Client;

public enum LaunchStage
{
    ValidatingBeforeUpdate, Cleaning, Downloading, VerifyingDownload,
    CreatingProcess, FinalIntegrityCheck, Starting, Running
}

public interface IGameLoader
{
    IGmlClientManager Manager { get; set; }
    IObservable<LaunchStage> StageChanged { get; }
    IObservable<Process> GameLaunched { get; }
    Task StartGameAsync(ResponseMessage<ProfileReadInfoDto?>? profileInfo, bool isOnline,
        CancellationToken cancellationToken = default);
    void ForceStop();
}
