// BlackMirrorPlugin.cs - IPuckPlugin entry point.
//
// Loaded by Puck's plugin system: the loader scans the plugin folder for a single DLL and
// instantiates the class implementing IPuckPlugin. OnEnable spins up the manager + Harmony
// patches; OnDisable tears everything back down (fully reversible).

using System;
using BlackMirror;
using HarmonyLib;
using UnityEngine;

public sealed class BlackMirrorPlugin : IPuckPlugin
{
    private Harmony _harmony;
    private GameObject _host;

    public bool OnEnable()
    {
        try
        {
            MirrorCfg.Initialize();

            _harmony = new Harmony("poncepuck.blackmirror");
            _harmony.PatchAll(typeof(BlackMirrorPlugin).Assembly);

            _host = new GameObject("[BlackMirror]");
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<MirrorManager>();

            // F1 control panel — client only (skip dedicated/batch servers with no display).
            if (!Application.isBatchMode &&
                UnityEngine.SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                _host.AddComponent<MirrorUI>();
            }

            MirrorCfg.Log("Enabled. F1 for panel. Chat: /mirror on|off | /mirror <name> | /mirror mode plane|point | /mirror puck on|off");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[BlackMirror] OnEnable failed: " + e);
            return false;
        }
    }

    public bool OnDisable()
    {
        try
        {
            if (_host != null) { UnityEngine.Object.Destroy(_host); _host = null; }
            _harmony?.UnpatchSelf();
            _harmony = null;
            MirrorCfg.Log("Disabled.");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[BlackMirror] OnDisable failed: " + e);
            return false;
        }
    }
}
