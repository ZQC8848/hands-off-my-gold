using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Unity keeps Android keystore passwords only in memory, and PICO's build validation
// refuses to build without them. This reads a machine-local properties file outside
// the repo (~/Keystores/callmemerlin-dev.properties) on every editor load.
// The file holds keystore=, alias=, storepass=, keypass= lines. If it is missing,
// nothing happens and the build stops at PICO's keystore validation as usual.
[InitializeOnLoad]
static class DevKeystoreLoader
{
    const string k_PropertiesPath = "Keystores/callmemerlin-dev.properties";

    static DevKeystoreLoader() => EditorApplication.delayCall += Apply;

    [MenuItem("Tools/PicoSwan/Reload Dev Keystore")]
    internal static void Apply()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), k_PropertiesPath);
        if (!File.Exists(path))
            return;

        var props = new Dictionary<string, string>();
        foreach (var line in File.ReadAllLines(path))
        {
            int eq = line.IndexOf('=');
            if (eq > 0)
                props[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
        }

        if (!props.TryGetValue("keystore", out var keystore) || !File.Exists(keystore))
        {
            Debug.LogWarning($"[DevKeystoreLoader] keystore missing or not found, check {path}");
            return;
        }

        PlayerSettings.Android.useCustomKeystore = true;
        PlayerSettings.Android.keystoreName = keystore;
        PlayerSettings.Android.keystorePass = props.GetValueOrDefault("storepass", "");
        PlayerSettings.Android.keyaliasName = props.GetValueOrDefault("alias", "");
        PlayerSettings.Android.keyaliasPass = props.GetValueOrDefault("keypass", "");
    }
}
