namespace FluentAria.Core.Models;

public enum DownloadTaskStatus
{
    Active,
    Waiting,
    Paused,
    Complete,
    Error,
    Removed
}

public enum EngineLifecycleState
{
    Stopped,
    Provisioning,
    Starting,
    Running,
    Error
}

public enum ThemePreference
{
    Default,
    Light,
    Dark
}

public enum CompletionSoundMode
{
    SystemDefault,
    CustomFile
}

public enum Aria2TaskEventType
{
    Start,
    Pause,
    Stop,
    Complete,
    BtComplete,
    Error
}
