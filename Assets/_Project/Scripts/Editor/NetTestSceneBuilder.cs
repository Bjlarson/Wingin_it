using System.Reflection;
using Unity.Cinemachine;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using WingingIt.CameraSystem;
using WingingIt.Maps;
using WingingIt.Net;
using B = WingingIt.Editor.FlightTestSceneBuilder;

namespace WingingIt.Editor
{
    /// <summary>
    /// Builds the network free-flight test: <c>Prefabs/Net/NetPlane.prefab</c> (a network object with a
    /// <see cref="NetworkPlane"/>, which makes the real plane on spawn) and <c>Scenes/NetTest.unity</c>, which holds the
    /// network manager and transport, the <see cref="NetSession"/> with its <see cref="NetMatch"/>,
    /// <see cref="NetAirDefense"/> and <see cref="NetPanel"/>, a map loader, the mode-piece builder, and the chase camera,
    /// and nothing from a map. It goes last in Build Settings: a build opens the main menu unless started
    /// with <c>-server</c>, <c>-host</c> or <c>-client</c> (<see cref="NetLaunch"/>).
    /// </summary>
    public static class NetTestSceneBuilder
    {
        public const string ScenePath = B.Root + "/Scenes/NetTest.unity";
        public const string NetPlanePath = B.Root + "/Prefabs/Net/NetPlane.prefab";
        const string DefaultMap = "Map_IslandV2";

        [MenuItem("Winging It/Network/Build Net Test Scene")]
        static void BuildFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                Build();
        }

        public static void Build()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(B.PrefabPath) == null)
                B.BuildAll();

            // Before the class stats: saving assets after them would unload them when the new scene opens.
            var netPlane = BuildNetPlanePrefab();
            var classes = B.CreateClassStats();
            var planePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(B.PrefabPath);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                Object.DestroyImmediate(light.gameObject); // the map brings its sun

            var rig = BuildCamera();
            var loader = new GameObject("Map Loader").AddComponent<MapLoader>();
            loader.Configure(DefaultMap, null);
            var pieces = new GameObject("Mode Pieces").AddComponent<ModePieceBuilder>();
            pieces.Configure(null, AssetDatabase.LoadAssetAtPath<ModePieceKit>(ModePieceKitBuilder.KitPath)); // the map comes with its scene

            var netGo = new GameObject("Network");
            netGo.AddComponent<NetworkManager>();
            netGo.AddComponent<UnityTransport>();
            var session = netGo.AddComponent<NetSession>();
            session.Configure(netPlane, planePrefab, classes,
                AssetDatabase.LoadAssetAtPath<InputActionAsset>(B.InputActionsPath), rig, loader, pieces);
            netGo.AddComponent<NetMatch>();
            netGo.AddComponent<NetAirDefense>();
            netGo.AddComponent<NetPanel>().Configure(session);
            // The on-screen stick and buttons, asleep until the local plane spawns and NetSession points them at it.
            var touch = FlightTestSceneBuilder.BuildTouchControls(null, null, null);
            touch.gameObject.SetActive(false);
            session.ConfigureControls(touch);

            EditorSceneManager.SaveScene(scene, ScenePath);
            B.AddSceneToBuildSettings(ScenePath, first: false);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Winging It] Built {ScenePath}");
        }

        /// <summary>The network object every player's plane spawns as: just the identity and the <see cref="NetworkPlane"/>.</summary>
        static GameObject BuildNetPlanePrefab()
        {
            B.EnsureFolder(System.IO.Path.GetDirectoryName(NetPlanePath)!.Replace('\\', '/'));
            var go = new GameObject("NetPlane");
            go.AddComponent<NetworkObject>();
            go.AddComponent<NetworkPlane>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, NetPlanePath);
            Object.DestroyImmediate(go);
            // The id clients find the prefab by comes from the saved asset's own id, so it can only be made now. Netcode
            // makes it when the asset validates, which a batch-mode save doesn't always trigger: ask for it.
            var netObject = prefab.GetComponent<NetworkObject>();
            typeof(NetworkObject).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(netObject, null);
            if (netObject.PrefabIdHash == 0)
                Debug.LogError($"[Winging It] {NetPlanePath} has no network prefab id");
            EditorUtility.SetDirty(prefab);
            AssetDatabase.SaveAssets();
            return prefab;
        }

        /// <summary>The main camera under Cinemachine, and the chase rig the local plane gets once it spawns.</summary>
        static FlightCameraRig BuildCamera()
        {
            var cam = Camera.main;
            cam.farClipPlane = 8000f;
            cam.nearClipPlane = 0.3f;
            cam.gameObject.AddComponent<CinemachineBrain>();
            cam.transform.SetPositionAndRotation(new Vector3(0f, 400f, -800f), Quaternion.Euler(15f, 0f, 0f));

            var rig = new GameObject("Camera Rig").AddComponent<FlightCameraRig>();
            var cmGo = new GameObject("CM Chase Camera");
            var cm = cmGo.AddComponent<CinemachineCamera>();
            cm.Follow = rig.transform;
            cm.Lens.FieldOfView = 60f;
            cm.Lens.NearClipPlane = 0.3f;
            cm.Lens.FarClipPlane = 8000f;
            cmGo.AddComponent<CinemachineHardLockToTarget>();
            cmGo.AddComponent<CinemachineRotateWithFollowTarget>();
            rig.SetCinemachineCamera(cm);
            rig.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            cmGo.transform.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            return rig;
        }
    }
}
