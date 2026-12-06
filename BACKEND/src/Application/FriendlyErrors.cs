using LocalAiServer.Application.Abstractions;

namespace LocalAiServer.Application;

/// <summary>One plain sentence per error code: what happened and what to do. Clients show these; codes stay stable for programs.</summary>
public static class FriendlyErrors
{
    public const string Unauthorized = "UNAUTHORIZED";
    public const string DeviceRevoked = "DEVICE_REVOKED";
    public const string QueueFull = "QUEUE_FULL";
    public const string DeviceQueueFull = "DEVICE_QUEUE_FULL";
    public const string Cancelled = "CANCELLED";
    public const string NotFound = "NOT_FOUND";
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string PairingInvalid = "PAIRING_CODE_INVALID";
    public const string PairingExpired = "PAIRING_EXPIRED";
    public const string PairingDenied = "PAIRING_DENIED";
    public const string TooManyAttempts = "TOO_MANY_ATTEMPTS";
    public const string ConfirmationRequired = "CONFIRMATION_REQUIRED";
    public const string NotEnoughDisk = "NOT_ENOUGH_DISK";
    public const string DownloadFailed = "DOWNLOAD_FAILED";
    public const string ChecksumMismatch = "CHECKSUM_MISMATCH";
    public const string LocalFileOnly = "LOCAL_FILE_ONLY";
    public const string HubUnavailable = "HUB_UNAVAILABLE";
    public const string LocalModelMissing = "LOCAL_MODEL_MISSING";
    public const string HubGated = "HUB_GATED";

    public static string For(string code) => code switch
    {
        Unauthorized => "This device is not paired with the server. Scan the pairing QR code again.",
        DeviceRevoked => "This device was removed by the server owner. Pair again to continue.",
        QueueFull => "The AI server is busy right now. Please try again in a moment.",
        DeviceQueueFull => "You already have questions waiting. Wait for them to finish first.",
        Cancelled => "The answer was stopped.",
        NotFound => "That item does not exist.",
        PairingInvalid => "That pairing code is not valid. Ask the server owner for a new QR code.",
        PairingExpired => "This pairing code has expired. Ask the server owner for a new QR code.",
        PairingDenied => "The server owner declined this device.",
        TooManyAttempts => "Too many attempts. Wait a minute and try again.",
        ConfirmationRequired => "This download is large. Confirm it before it starts.",
        NotEnoughDisk => "There is not enough free disk space for this model.",
        DownloadFailed => "The download failed. Check the internet connection and try again.",
        ChecksumMismatch => "Model verification failed: the file is damaged. Repair the download?",
        LocalFileOnly => "This model is a file that was already on this computer. It is used where it is and cannot be downloaded or repaired here.",
        HubUnavailable => "Hugging Face could not be reached. Check the internet connection; models already on this computer keep working.",
        HubGated => "This model needs a signed-in Hugging Face account and an accepted licence, which the server does not use. Choose another repository.",
        LocalModelMissing => "That model file is no longer where it was found. Scan this computer again.",
        RuntimeErrors.EngineNotInstalled => "The AI engine is not installed yet. Install a model to set it up.",
        RuntimeErrors.EngineDownloadFailed => "The AI engine could not be downloaded. Check the internet connection and try again.",
        RuntimeErrors.Unsupported => "This computer's system is not supported by the built-in AI engine.",
        RuntimeErrors.NoModel => "No AI model is installed yet. Choose and download a model first.",
        RuntimeErrors.ModelNotInstalled => "The selected model is not installed. Download it first.",
        RuntimeErrors.ModelCorrupt => "Model verification failed. Repair the download?",
        RuntimeErrors.LowMemory => "This computer does not have enough available memory for this model. Close some programs or choose a faster model.",
        RuntimeErrors.StartFailed => "The AI engine could not start. It will be checked and repaired automatically; try again.",
        RuntimeErrors.Crashed => "The AI engine stopped unexpectedly and is restarting. Try again in a moment.",
        RuntimeErrors.NotLoaded => "The AI is not running. Start it from the server's AI page.",
        RuntimeErrors.InferenceFailed => "The AI could not answer this time. Please try again.",
        _ => "Something went wrong. Please try again.",
    };
}
