using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace WingingIt.Net
{
    /// <summary>
    /// A server running on Edgegap: it was started for one match group and should go away once empty, so nothing is
    /// paid for while nobody plays. Exiting isn't enough (Edgegap restarts a server process that ends), so it asks
    /// Edgegap to stop its deployment first, through the URL and one-time token Edgegap gives every container
    /// (<c>ARBITRIUM_DELETE_URL</c>, <c>ARBITRIUM_DELETE_TOKEN</c>). Anywhere else it just quits.
    /// </summary>
    public static class HostedServer
    {
        public static string DeleteUrl => Environment.GetEnvironmentVariable("ARBITRIUM_DELETE_URL");
        public static string DeleteToken => Environment.GetEnvironmentVariable("ARBITRIUM_DELETE_TOKEN");
        /// <summary>The deployment's id on Edgegap, null when not hosted there.</summary>
        public static string RequestId => Environment.GetEnvironmentVariable("ARBITRIUM_REQUEST_ID");
        public static bool OnEdgegap => !string.IsNullOrEmpty(DeleteUrl);

        public static IEnumerator StopAndQuit()
        {
            if (OnEdgegap)
            {
                using var request = UnityWebRequest.Delete(DeleteUrl);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Authorization", DeleteToken ?? "");
                request.timeout = 10;
                yield return request.SendWebRequest();
                Debug.Log($"[Net] Asked Edgegap to stop deployment {RequestId}: {request.responseCode} {request.error}");
                yield return new WaitForSecondsRealtime(30f); // Edgegap ends the container (SIGTERM) itself
            }
            Application.Quit();
        }
    }
}
