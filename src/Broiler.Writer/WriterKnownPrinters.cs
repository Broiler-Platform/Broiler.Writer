using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Broiler.UI;

namespace Broiler.Writer;

/// <summary>
/// A print host that has been asked for its printers already, for a print dialog that opens without
/// waiting for them.
/// </summary>
/// <remarks>
/// The dialog asks for the printers while it is being made, and then for what the default one can do,
/// which on Windows loads the driver of that. Both wait for the system, for 17 seconds once on a
/// machine that had just started, so both are asked here first and on another thread. It asks about
/// another printer only when one is chosen, and that question still goes to the system.
/// </remarks>
internal sealed class WriterKnownPrinters : IUiPrintHost
{
    private readonly IUiPrintHost _host;
    private readonly IReadOnlyList<UiPrinterInfo> _printers = [];
    private readonly ExceptionDispatchInfo? _failure;
    private readonly string? _first;
    private readonly UiPrinterCapabilities _capabilities = UiPrinterCapabilities.Unknown;

    /// <summary>Asks <paramref name="host"/>, which can take long. What goes wrong is kept for the dialog.</summary>
    public WriterKnownPrinters(IUiPrintHost host)
    {
        _host = host;
        try
        {
            _printers = host.GetPrinters();

            // The one that the dialog begins with.
            _first = (_printers.FirstOrDefault(printer => printer.IsDefault) ?? _printers.FirstOrDefault())?.Name;
        }
        catch (Exception exception)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            return;
        }

        if (string.IsNullOrEmpty(_first))
            return;

        try
        {
            _capabilities = host.GetCapabilities(_first);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The dialog takes a printer that does not answer for one it knows nothing about, and
            // asking it again would only make the window wait.
        }
    }

    public bool ShowsSystemPrintDialog => _host.ShowsSystemPrintDialog;

    /// <summary>The printers there were. It fails as the host did, because what to say about that is up to the dialog.</summary>
    public IReadOnlyList<UiPrinterInfo> GetPrinters()
    {
        _failure?.Throw();
        return _printers;
    }

    public UiPrinterCapabilities GetCapabilities(string printerName) =>
        string.Equals(printerName, _first, StringComparison.Ordinal) ? _capabilities : _host.GetCapabilities(printerName);

    public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
        _host.PrintAsync(job, cancellationToken);
}
