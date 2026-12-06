namespace ansekai
{
    // A vector that goes to the server and comes back as one: the code of a room sees a vector, JSON writes it as {"$v": [x, y, z]}
    // The core has no reference to Unity, AnsekaiUnityExtensions turns it into a Vector3
    public readonly struct Vec3
    {
        public readonly float x;
        public readonly float y;
        public readonly float z;

        public Vec3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public override string ToString() => "(" + x + ", " + y + ", " + z + ")";
    }
}
