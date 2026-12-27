using System.Runtime.CompilerServices;
using ReactiveUI;
using ReactiveUI.Builder;

namespace Kageyomi.App.Tests.Infrastructure;

internal static class ReactiveUiTestBootstrap
{
    // Testhost не вызывает Program.Main и AppBuilder.UseReactiveUI.
    // Инициализируем общие службы один раз до запуска любых тестов.
    [ModuleInitializer]
    internal static void Initialize()
    {
        RxAppBuilder.CreateReactiveUIBuilder()
            .WithCoreServices()
            .BuildApp();
    }
}
