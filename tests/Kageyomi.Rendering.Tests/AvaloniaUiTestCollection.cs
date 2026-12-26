using Xunit;

namespace Kageyomi.Rendering.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AvaloniaUiTestCollection
{
    public const string Name = "AvaloniaUi";
}
