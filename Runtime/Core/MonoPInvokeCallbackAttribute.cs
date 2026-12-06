using System;

namespace ansekai
{
    // IL2CPP finds a method that native code calls back by this name, the one of Unity can't be named here because the core has no reference to it
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MonoPInvokeCallbackAttribute : Attribute
    {
        public MonoPInvokeCallbackAttribute(Type delegate_type)
        {
        }
    }
}
