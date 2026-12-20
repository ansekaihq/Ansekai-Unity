using UnityEngine;

namespace ansekai
{
    // Ansekai > Export Scene leaves this object and everything under it out of the world, like a collider only the camera or a trigger of the client needs
    [DisallowMultipleComponent]
    public sealed class AnsekaiIgnore : MonoBehaviour
    {
    }
}
