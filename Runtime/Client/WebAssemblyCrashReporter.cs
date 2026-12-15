using System;
using System.Collections.Generic;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
using BugSplatUnity.Runtime.Settings;
using BugSplatUnity.Runtime.Util;

namespace BugSplatUnity.Runtime.Client
{
    internal class WebAssemblyCrashReporter
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void BugSplatWebGL_Configure(string configJson, string attributesJson);

        [DllImport("__Internal")]
        private static extern void BugSplatWebGL_Disable();

        [DllImport("__Internal")]
        private static extern int BugSplatWebGL_AddMemoryAttachment(string fileName, IntPtr data, int size);

        [DllImport("__Internal")]
        private static extern void BugSplatWebGL_RemoveMemoryAttachment(string fileName);
#endif

        // Copied from the player's memory into the report when a WebAssembly crash is caught.
        internal static bool AddMemoryAttachment(string fileName, IntPtr data, int size)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return BugSplatWebGL_AddMemoryAttachment(fileName, data, size) == 1;
#else
            return false;
#endif
        }

        internal static void RemoveMemoryAttachment(string fileName)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            BugSplatWebGL_RemoveMemoryAttachment(fileName);
#endif
        }

        private readonly string database;
        private readonly string application;
        private readonly string version;
        private readonly IClientSettingsRepository clientSettings;

        internal bool Enabled { get; private set; }

        internal WebAssemblyCrashReporter(string database, string application, string version, IClientSettingsRepository clientSettings)
        {
            this.database = database;
            this.application = application;
            this.version = version;
            this.clientSettings = clientSettings;
        }

        internal void Enable()
        {
            Enabled = true;
            Sync();
        }

        internal void Disable()
        {
            Enabled = false;
#if UNITY_WEBGL && !UNITY_EDITOR
            BugSplatWebGL_Disable();
#endif
        }

        internal void Sync()
        {
            if (!Enabled)
            {
                return;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            BugSplatWebGL_Configure(ConfigJson(), AttributesJson.Serialize(clientSettings.Attributes));
#endif
        }

        internal string ConfigJson()
        {
            return AttributesJson.Serialize(new Dictionary<string, string>
            {
                { "database", database },
                { "application", application },
                { "version", version },
                { "key", clientSettings.Key },
                { "user", clientSettings.User },
                { "email", clientSettings.Email },
                { "description", clientSettings.Description },
                { "notes", clientSettings.Notes }
            });
        }
    }
}
