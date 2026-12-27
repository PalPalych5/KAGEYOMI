using System;
using Kageyomi.App.Models;
using ReactiveUI;

namespace Kageyomi.App.ViewModels;

/// <summary>
/// Строка адреса на экране создания матча. Хранит происхождение адреса для компактной
/// подписи и локальное состояние копирования, не открывая сетевых соединений.
/// </summary>
public sealed class LanAddressOption : ReactiveObject
{
    private bool _isCopied;

    public LanAddressOption(LanAddressCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        Address = candidate.Address;
        InterfaceName = candidate.InterfaceName;
        Kind = candidate.Kind;
        HasDefaultGateway = candidate.HasDefaultGateway;
    }

    public string Address { get; }

    public string InterfaceName { get; }

    public LanAddressKind Kind { get; }

    public bool HasDefaultGateway { get; }

    /// <summary>Короткая функциональная подпись под адресом: название интерфейса (и APIPA при автонастройке).</summary>
    public string Descriptor
    {
        get
        {
            var isApipa = LanSetupRules.TryParseIPv4(Address, out var parsed) && LanSetupRules.IsApipaIPv4(parsed!);
            if (isApipa)
            {
                return string.IsNullOrWhiteSpace(InterfaceName)
                    ? "Автонастройка (APIPA)"
                    : $"{InterfaceName} · APIPA";
            }

            return string.IsNullOrWhiteSpace(InterfaceName)
                ? "Локальная сеть"
                : InterfaceName;
        }
    }

    public bool IsCopied
    {
        get => _isCopied;
        internal set
        {
            if (_isCopied == value)
                return;

            this.RaiseAndSetIfChanged(ref _isCopied, value);
        }
    }

    public string CopyAutomationName => $"Копировать адрес {Address}";
}
