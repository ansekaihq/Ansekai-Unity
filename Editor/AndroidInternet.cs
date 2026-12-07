#if UNITY_ANDROID
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace ansekai.editor
{
    // Unity asks for the internet on Android only when a script uses its own networking, the SDK connects from its native library
    // so every Android build of a game with this package asks for it, or each call would end with network_error
    sealed class AndroidInternet : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            PlayerSettings.Android.forceInternetPermission = true;
        }
    }
}
#endif
