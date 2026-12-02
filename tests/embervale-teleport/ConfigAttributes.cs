// Metadata-only stand-ins for the SDK-free simulation project.
namespace Kiln;

internal sealed class RequiresRestartAttribute : Attribute;
internal sealed class CommentAttribute(string text) : Attribute
{
    public string Text { get; } = text;
}
