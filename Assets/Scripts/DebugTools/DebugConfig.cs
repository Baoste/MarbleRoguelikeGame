using System;
using System.IO;
using System.Security;
using UnityEngine;

namespace MarblesECS.DebugTools
{
    internal static class DebugConfig
    {
        internal static bool Enabled()
        {
            if (Application.isEditor) return true;
            if (Application.platform != RuntimePlatform.WindowsPlayer &&
                Application.platform != RuntimePlatform.LinuxPlayer &&
                Application.platform != RuntimePlatform.OSXPlayer) return false;

            var directory = Application.platform == RuntimePlatform.OSXPlayer
                ? Path.Combine(Application.dataPath, "MacOS")
                : Path.GetDirectoryName(Application.dataPath);
            return Read(Path.Combine(directory, "debug.json"));
        }

        internal static bool Read(string path)
        {
            try
            {
                return File.Exists(path) && ConfigJson.ReadBool(File.ReadAllText(path), path, "enabled");
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is SecurityException || error is NotSupportedException)
            {
                Debug.LogWarning($"无法读取开发者配置，控制台已关闭。{error.Message}");
                return false;
            }
        }
    }
}
