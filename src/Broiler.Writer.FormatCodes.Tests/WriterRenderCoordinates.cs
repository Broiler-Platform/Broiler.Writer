using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;

namespace Broiler.Writer.FormatCodes.Tests;

internal static class WriterRenderCoordinates
{
    internal static BMatrix3x2 TransformFor(BRenderList frame, BRenderCommand target)
    {
        var stack = new Stack<BMatrix3x2>();
        var transform = BMatrix3x2.Identity;
        foreach (var command in frame.Commands)
        {
            if (ReferenceEquals(command, target)) return transform;
            if (command is BRenderCommand.PushTransform push)
            {
                stack.Push(transform);
                transform = push.Transform * transform;
            }
            else if (command is BRenderCommand.PopTransform) transform = stack.Pop();
        }
        throw new InvalidOperationException("Command is not in the frame.");
    }

    internal static BRect ImageBounds(BRenderList frame, BRenderCommand.DrawImage image)
    {
        var transform = TransformFor(frame, image);
        var start = transform.Transform(new BPoint(image.Destination.Left, image.Destination.Top));
        var end = transform.Transform(new BPoint(image.Destination.Right, image.Destination.Bottom));
        return new(start.X, start.Y, end.X - start.X, end.Y - start.Y);
    }

    /// <summary>
    /// Every run of text with the box it covers on screen. A page is drawn through a transform, so
    /// neither the origin nor the font size of its text says by itself where or how large it is.
    /// </summary>
    internal static (string Text, BRect Bounds)[] ScreenTextBounds(BRenderList frame) =>
        [.. frame.Commands.OfType<BRenderCommand.DrawText>().Select(text =>
        {
            var transform = TransformFor(frame, text);
            var start = transform.Transform(text.Origin);
            var end = transform.Transform(new BPoint(
                text.Origin.X + BTextMeasurer.MeasureAdvance(text.Text.Text, text.Text.Font),
                text.Origin.Y + BTextMeasurer.GetLineHeight(text.Text.Font)));
            return (text.Text.Text, new BRect(start.X, start.Y, end.X - start.X, end.Y - start.Y));
        })];

    internal static IEnumerable<BRenderCommand.DrawText> ScreenText(BRenderList frame) =>
        frame.Commands.OfType<BRenderCommand.DrawText>().Select(text => text with { Origin = TransformFor(frame, text).Transform(text.Origin) });
}
