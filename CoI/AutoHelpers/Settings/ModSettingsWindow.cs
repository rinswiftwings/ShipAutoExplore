using System;
using System.Collections.Generic;
using System.Linq;
using Mafi;
using Mafi.Localization;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace CoI.AutoHelpers.Settings;

internal sealed class ModSettingsWindow : Window {
    private readonly Column m_tabsSlot;
    private string? m_activeModId;
    private readonly Dictionary<string, int> m_activeNestedTabOrderByModId = new();

    public ModSettingsWindow(ModSettingsHostMb host)
        : base(ModSettings.Loc("Title", "Mod Settings"), false) {

        WindowSize(new Px(760f), new Px(720f));
        CloseOnClickOutside();
        m_tabsSlot = new Column().FlexGrow(1).AlignItemsStretch();
        Body.Add(m_tabsSlot);
    }

    public void RebuildTabs(IReadOnlyList<ModSettingsTab> tabs) {
        m_tabsSlot.Clear();
        if (tabs.Count == 0) {
            m_tabsSlot.Add(new Label(ModSettings.Loc("NoTabs", "No mod settings registered.")));
            return;
        }

        var modTabs = new TabContainer();
        var modIdByContent = new Dictionary<UiComponent, string>();
        modTabs.OnTabActivate(() => {
            UiComponent? active = modTabs.ActiveTab.ValueOrNull;
            if (active != null && modIdByContent.TryGetValue(active, out string? modId))
                m_activeModId = modId;
        });

        string? requestedActiveModId = m_activeModId;
        bool restoreSelection = !string.IsNullOrWhiteSpace(requestedActiveModId)
            && tabs.Any(t => t.ModId == requestedActiveModId);

        foreach (IGrouping<string, ModSettingsTab> group in tabs
                     .GroupBy(t => t.ModId)
                     .OrderBy(g => g.Min(t => t.Order))) {

            List<ModSettingsTab> groupTabs = group.OrderBy(t => t.Order).ThenBy(t => t.Title.Value).ToList();
            if (groupTabs.Count == 0) continue;

            ModSettingsTab first = groupTabs[0];
            UiComponent content = groupTabs.Count == 1
                ? BuildTabContent(first)
                : BuildNestedTabs(groupTabs);
            modIdByContent[content] = first.ModId;
            modTabs.AddTab(
                first.ModName,
                content,
                first.ModIconAssetPath ?? first.IconAssetPath,
                null,
                restoreSelection && first.ModId == requestedActiveModId,
                true,
                false,
                null);
        }

        m_tabsSlot.Add(modTabs);
    }

    private UiComponent BuildNestedTabs(IReadOnlyList<ModSettingsTab> tabs) {
        var nestedTabs = new TabContainer();
        var orderByContent = new Dictionary<UiComponent, int>();
        nestedTabs.OnTabActivate(() => {
            UiComponent? active = nestedTabs.ActiveTab.ValueOrNull;
            if (active != null && orderByContent.TryGetValue(active, out int order))
                m_activeNestedTabOrderByModId[tabs[0].ModId] = order;
        });

        bool restoreNested = m_activeNestedTabOrderByModId.TryGetValue(tabs[0].ModId, out int rememberedOrder)
            && tabs.Any(t => t.Order == rememberedOrder);

        foreach (ModSettingsTab tab in tabs) {
            UiComponent content = BuildTabContent(tab);
            orderByContent[content] = tab.Order;
            nestedTabs.AddTab(
                tab.Title,
                content,
                tab.IconAssetPath,
                null,
                restoreNested && tab.Order == rememberedOrder,
                false,
                false,
                null);
        }
        return nestedTabs;
    }

    private static UiComponent BuildTabContent(ModSettingsTab tab) {
        try {
            return tab.BuildContent();
        } catch {
            return new Label(ModSettings.Loc("TabError", "This settings tab failed to load."));
        }
    }
}
