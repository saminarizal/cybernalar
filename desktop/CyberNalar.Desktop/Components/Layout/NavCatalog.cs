using MudBlazor;

namespace CyberNalar.Desktop.Components.Layout;

/// <summary>
/// Struktur navigasi (docs/08 §3). Hanya halaman yang benar-benar berfungsi yang punya tautan;
/// modul yang belum dibangun tercantum di <see cref="Planned"/> tanpa tautan (label "Direncanakan").
/// </summary>
public static class NavCatalog
{
    public sealed record NavItem(string Href, string Title, string Icon, bool ExactMatch = false);

    public sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

    public sealed record PlannedItem(string Title, int Phase);

    public static readonly IReadOnlyList<NavGroup> Groups =
    [
        new("Ringkasan",
        [
            new("", "Ringkasan", Icons.Material.Rounded.SpaceDashboard, ExactMatch: true),
        ]),
        new("Sistem",
        [
            new("about", "Tentang CyberNalar", Icons.Material.Rounded.Info),
        ]),
    ];

    /// <summary>Modul yang direncanakan — tidak punya halaman, tidak bisa diklik.</summary>
    public static readonly IReadOnlyList<PlannedItem> Planned =
    [
        new("Penugasan", 2),
        new("Impor hasil pemindaian", 2),
        new("Temuan", 2),
        new("Audit log", 2),
        new("Data intel (KEV, EPSS, CWE)", 4),
        new("Prioritas remediasi", 4),
        new("Penjelasan AI dan validasi", 5),
        new("Lab riset", 6),
        new("Laporan", 7),
        new("Pengaturan", 7),
    ];
}
