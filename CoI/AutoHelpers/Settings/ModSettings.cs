using System;
using System.Collections.Generic;
using System.Reflection;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit;
using Mafi.Unity.UiToolkit.Component;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CoI.AutoHelpers.Settings;

/// <summary>
/// Shared mod-settings host registration (vendored from Kayser's CoI.AutoHelpers pattern).
/// Multiple mods may embed this type; tabs register with whichever host GameObject already exists.
/// </summary>
public static class ModSettings {
    private const string HostObjectName = "CoI.AutoHelpers.ModSettingsHost";

    private static readonly List<ModSettingsTab> s_pendingTabs = new();
    private static ModSettingsHostMb? s_localHost;

    public static void EnsureInitialized(
        HudController hudController,
        UiRoot uiRoot,
        IRootEscapeManager escapeManager) {

        if (TryFindExternalHost(out object? host) && host != null) {
            InvokeInitialize(host, hudController, uiRoot, escapeManager);
            FlushPendingTabs();
            return;
        }

        if (s_localHost == null) {
            GameObject go = GameObject.Find(HostObjectName);
            if (go == null) {
                go = new GameObject(HostObjectName);
                Object.DontDestroyOnLoad(go);
            }
            s_localHost = go.GetComponent<ModSettingsHostMb>();
            if (s_localHost == null)
                s_localHost = go.AddComponent<ModSettingsHostMb>();
        }

        s_localHost.Initialize(hudController, uiRoot, escapeManager);
        FlushPendingTabs();
    }

    public static void RegisterTab(ModSettingsTab tab) {
        if (tab == null) return;

        if (TryFindExternalHost(out object? host) && host != null)
            InvokeRegisterTab(host, tab);
        else if (s_localHost != null)
            s_localHost.RegisterTab(tab);
        else
            s_pendingTabs.Add(tab);
    }

    internal static LocStrFormatted Loc(string idSuffix, string text) {
        LocStr loc = LocalizationManager.CreateAlreadyLocalizedStr(
            "CoI_AutoHelpers_ModSettings_" + idSuffix, text);
        return loc.AsFormatted;
    }

    private static void FlushPendingTabs() {
        if (s_pendingTabs.Count == 0) return;
        ModSettingsTab[] pending = s_pendingTabs.ToArray();
        s_pendingTabs.Clear();
        foreach (ModSettingsTab tab in pending)
            RegisterTab(tab);
    }

    private static bool TryFindExternalHost(out object? host) {
        host = null;
        GameObject go = GameObject.Find(HostObjectName);
        if (go == null) return false;

        foreach (MonoBehaviour component in go.GetComponents<MonoBehaviour>()) {
            if (component == null) continue;
            Type type = component.GetType();
            if (type.FullName == "CoI.AutoHelpers.Settings.ModSettingsHostMb"
                && type.Assembly != typeof(ModSettings).Assembly) {
                host = component;
                return true;
            }
        }
        return false;
    }

    private static void InvokeInitialize(
        object host,
        HudController hudController,
        UiRoot uiRoot,
        IRootEscapeManager escapeManager) {

        host.GetType().GetMethod(
            "Initialize",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.Invoke(host, new object[] { hudController, uiRoot, escapeManager });
    }

    private static void InvokeRegisterTab(object host, ModSettingsTab tab) {
        MethodInfo? method = host.GetType().GetMethod(
            "RegisterExternalTab",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] {
                typeof(string), typeof(LocStrFormatted), typeof(LocStrFormatted),
                typeof(int), typeof(Func<UiComponent>), typeof(string), typeof(string)
            },
            null);

        if (method != null) {
            method.Invoke(host, new object?[] {
                tab.ModId, tab.ModName, tab.Title, tab.Order, tab.BuildContent,
                tab.IconAssetPath ?? string.Empty, tab.ModIconAssetPath ?? string.Empty
            });
            return;
        }

        method = host.GetType().GetMethod(
            "RegisterExternalTab",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] {
                typeof(string), typeof(LocStrFormatted), typeof(LocStrFormatted),
                typeof(int), typeof(Func<UiComponent>), typeof(string)
            },
            null);

        if (method != null) {
            method.Invoke(host, new object?[] {
                tab.ModId, tab.ModName, tab.Title, tab.Order, tab.BuildContent,
                tab.IconAssetPath ?? string.Empty
            });
            return;
        }

        host.GetType().GetMethod(
            "RegisterExternalTab",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            new[] {
                typeof(string), typeof(LocStrFormatted), typeof(LocStrFormatted),
                typeof(int), typeof(Func<UiComponent>)
            },
            null)?.Invoke(host, new object?[] {
            tab.ModId, tab.ModName, tab.Title, tab.Order, tab.BuildContent
        });
    }
}
