// IL2CPP finds a method that native code calls back by the attribute of Unity, AOT.MonoPInvokeCallback
// Outside Unity, where the core is tested, there is no AOT namespace, so the same name is made here
#if !UNITY_5_3_OR_NEWER
using System;

namespace AOT
{
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MonoPInvokeCallbackAttribute : Attribute
    {
        public MonoPInvokeCallbackAttribute(Type delegate_type)
        {
        }
    }
}
#endif
