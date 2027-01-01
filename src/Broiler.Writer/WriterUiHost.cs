using System;
using Broiler.Graphics;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.UI;

namespace Broiler.Writer;

/// <summary>
/// The Writer's platform-neutral <see cref="IUiHost"/>. It is unsealed so a head that can open
/// real secondary windows — currently only the Windows one — can add the optional
/// <c>IUiWindowHost</c> capability on top without restating the rendering, clipboard, caret and
/// image policy recorded here.
/// </summary>
internal class WriterUiHost : IUiHost, IUiClipboardHost, IUiTextInputHost, IUiImageHost, IWriterCaretHost, IDisposable
{
    private readonly Func<BSize> _getViewportSize;
    private readonly Func<double> _getScale;
    private readonly Action _invalidate;
    private readonly Action<BRenderList> _present;
    private readonly Func<string?>? _getClipboardText;
    private readonly Action<string>? _setClipboardText;
    private readonly Action<UiTextCaretInfo?>? _caretChanged;
    private readonly Func<IBroilerRenderer?>? _getRenderer;

    public WriterUiHost(
        Func<BSize> getViewportSize,
        Func<double> getScale,
        Action invalidate,
        Action<BRenderList> present,
        Func<string?>? getClipboardText = null,
        Action<string>? setClipboardText = null,
        Action<UiTextCaretInfo?>? caretChanged = null,
        Func<IBroilerRenderer?>? getRenderer = null)
    {
        _getViewportSize = getViewportSize ?? throw new ArgumentNullException(nameof(getViewportSize));
        _getScale = getScale ?? throw new ArgumentNullException(nameof(getScale));
        _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
        _present = present ?? throw new ArgumentNullException(nameof(present));
        _getClipboardText = getClipboardText;
        _setClipboardText = setClipboardText;
        _caretChanged = caretChanged;
        _getRenderer = getRenderer;
    }

    public BSize ViewportSize => _getViewportSize();

    public double Scale => _getScale();

    public bool IsInvalidated { get; private set; } = true;

    public BRenderList? LastRenderList { get; private set; }

    public UiTextCaretInfo? LastCaret { get; private set; }

    public BRenderList CreateRenderList(int capacity = 0) => new(capacity);

    public void RequestInvalidate()
    {
        IsInvalidated = true;
        _invalidate();
    }

    public void Invalidate(UiInvalidation invalidation) => RequestInvalidate();

    /// <summary>Draws over every frame once it is finished, on top of any dialog.</summary>
    public Action<BRenderList>? Overlay { get; set; }

    public void Present(BRenderList renderList)
    {
        Overlay?.Invoke(renderList);
        _present(renderList);
        LastRenderList = renderList;
        IsInvalidated = false;
    }

    /// <summary>
    /// The platform clipboard, or none at all.
    ///
    /// There is deliberately no private string standing in when the shell wired
    /// no accessor: a fallback makes copy and paste appear to work while
    /// interoperating with nothing else on the machine — copy in Writer, paste
    /// in a browser, and the browser produces whatever was copied before. With
    /// none, the editing commands report themselves unavailable, which is true.
    /// </summary>
    public bool TryGetText(out string text)
    {
        text = _getClipboardText?.Invoke() ?? string.Empty;
        return text.Length > 0;
    }

    public void SetText(string text) => _setClipboardText?.Invoke(text ?? string.Empty);

    public void PublishCaret(UiTextCaretInfo caret)
    {
        LastCaret = caret;
        _caretChanged?.Invoke(caret);
    }

    /// <summary>
    /// Uploads a document image to the renderer backing this host. A host built
    /// without a renderer — the headless test host, and any surface that only
    /// captures render lists — reports failure, and the editor then draws the
    /// picture's outline instead.
    /// </summary>
    public BImageHandle CreateImage(ReadOnlySpan<byte> encodedImage)
    {
        IBroilerRenderer? renderer = _getRenderer?.Invoke();
        if (renderer is null || encodedImage.IsEmpty)
            return BImageHandle.Invalid;

        try
        {
            return renderer.CreateImage(encodedImage);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A document can carry any bytes at all; a decoder that rejects them
            // must not take down the frame.
            return BImageHandle.Invalid;
        }
    }

    /// <summary>
    /// Uploads a document image held as decoded samples - every picture an
    /// opened PDF carries - to the renderer as it is, with nothing to decode.
    /// Without this, the editor had no bytes to hand over for such a picture
    /// and drew its outline.
    /// </summary>
    public BImageHandle CreateImage(BPixelBuffer pixels)
    {
        IBroilerRenderer? renderer = _getRenderer?.Invoke();
        if (renderer is null)
            return BImageHandle.Invalid;

        try
        {
            return renderer.CreateImage(pixels);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The same rule as for bytes: a backend that refuses a picture must
            // not take down the frame.
            return BImageHandle.Invalid;
        }
    }

    public void ReleaseImage(BImageHandle image)
    {
        if (!image.IsValid)
            return;

        _getRenderer?.Invoke()?.ReleaseImage(image);
    }

    public void ClearCaret(UiElement owner)
    {
        if (LastCaret?.Owner == owner)
        {
            LastCaret = null;
            _caretChanged?.Invoke(null);
        }
    }

    public void Dispose() => Dispose(true);

    protected virtual void Dispose(bool disposing)
    {
    }
}
