using Xunit;

namespace Kageyomi.App.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AvaloniaUiTestCollection
{
    public const string Name = "AvaloniaUI";
}
