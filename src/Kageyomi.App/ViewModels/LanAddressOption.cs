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
    }

    public string Address { get; }

    public string InterfaceName { get; }

    public LanAddressKind Kind { get; }

    /// <summary>Короткая функциональная подпись под адресом: интерфейс и тип сети.</summary>
    public string Descriptor => Kind switch
    {
        LanAddressKind.Loopback => "Этот же компьютер",
        LanAddressKind.VirtualAdapter => string.IsNullOrWhiteSpace(InterfaceName)
            ? "Виртуальный адаптер"
            : $"{InterfaceName} · виртуальный адаптер",
        _ => string.IsNullOrWhiteSpace(InterfaceName)
            ? "Локальная сеть"
            : $"{InterfaceName} · локальная сеть"
    };

    public bool IsCopied
    {
        get => _isCopied;
        internal set
        {
            if (_isCopied == value)
                return;

            this.RaiseAndSetIfChanged(ref _isCopied, value);
            this.RaisePropertyChanged(nameof(CopyLabel));
        }
    }

    public string CopyLabel => IsCopied ? "Скопировано" : "Копировать";

    public string CopyAutomationName => $"Копировать адрес {Address}";
}
