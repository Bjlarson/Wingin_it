using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.Core;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Cloud
{
    /// <summary>
    /// The profile's cloud save on Unity Gaming Services: anonymous Unity Authentication (one player per install,
    /// the session kept by the SDK so the same player comes back) and one Cloud Save player item,
    /// <see cref="Key"/>, holding the <see cref="ProfileData"/> JSON. This assembly compiles only when the Cloud Save
    /// package is installed (the WINGINGIT_UGS version define), so the game builds and plays offline without it.
    /// </summary>
    public sealed class UgsProfileBackend : ICloudProfileBackend
    {
        public const string Key = "profile";

        public async Task<string> SignIn()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
                await UnityServices.InitializeAsync();
            var auth = AuthenticationService.Instance;
            if (!auth.IsSignedIn)
                await auth.SignInAnonymouslyAsync();
            return auth.PlayerId;
        }

        public async Task<string> Load()
        {
            var items = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { Key });
            return items.TryGetValue(Key, out var item) ? item.Value.GetAsString() : null;
        }

        public Task Save(string json) =>
            CloudSaveService.Instance.Data.Player.SaveAsync(new Dictionary<string, object> { { Key, json } });

        /// <summary>
        /// Starts the cloud save at boot for a player's game: not for dedicated servers or headless test clients
        /// (batch mode), not with <c>-nocloud</c>, and not before the project is linked to a Unity Cloud project.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            if (Application.isBatchMode)
                return;
            foreach (string arg in Environment.GetCommandLineArgs())
                if (string.Equals(arg, "-nocloud", StringComparison.OrdinalIgnoreCase))
                {
                    Debug.Log("[Cloud] -nocloud: playing from the local save only");
                    return;
                }
            if (string.IsNullOrEmpty(Application.cloudProjectId))
            {
                Debug.Log("[Cloud] This build isn't linked to a Unity Cloud project; playing from the local save only");
                return;
            }
            ProfileSync.Begin(new UgsProfileBackend());
        }
    }
}
