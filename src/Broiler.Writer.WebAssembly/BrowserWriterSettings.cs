namespace Broiler.Writer.WebAssembly;

/// <summary>
/// Settings in the browser's local storage, which belongs to this browser and this address. A page
/// that is not allowed any starts the same way every time.
/// </summary>
internal sealed class BrowserWriterSettings : IWriterSettings
{
    public string? Read() => BrowserInterop.ReadSettings();

    public void Write(string settings) => BrowserInterop.WriteSettings(settings);
}
