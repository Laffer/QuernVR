using UnityEngine;
using UnityEngine.SceneManagement;

namespace Doorstop
{
    public static class Entrypoint
    {
        public static void Start()
        {
            SceneManager.sceneLoaded += Install;
        }

        private static void Install(Scene scene, LoadSceneMode mode)
        {
            SceneManager.sceneLoaded -= Install;
            var host = new GameObject("Quern VR");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<QuernVR.StereoDriver>();
        }
    }
}
