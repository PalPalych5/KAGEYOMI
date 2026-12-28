using Xunit;

namespace Kageyomi.App.Tests.Infrastructure;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AvaloniaUiTestCollection
{
    public const string Name = "AvaloniaUI";
}
