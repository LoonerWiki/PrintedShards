// Compile-only game API. Never install this assembly.
using UnityEngine;
[assembly: System.Runtime.CompilerServices.ReferenceAssembly]

public class BalloonDebris : MonoBehaviour {}
public class BalloonDefinition : ScriptableObject { public bool keepShape; }
public class BalloonBodyPhysics : MonoBehaviour
{
    public float Radius { get; }
    public Vector3 MeanVelocity { get; }
    public BalloonDefinition Definition { get; }
}
public class TiedBalloon : MonoBehaviour
{
    public float Radius { get; }
    public Rigidbody Body { get; }
}
public class BasementRoom : MonoBehaviour
{
    public enum RoomKind { Bedroom = 1 }
    public RoomKind CurrentRoom { get; }
}
public static class BalloonImagePrints
{
    public static float SizeFor(BalloonDefinition definition) => throw new System.NotSupportedException();
}
public static class BalloonPopEffects
{
    public const int SlowMo = 5;
    public static bool IsOn(int effect) => throw new System.NotSupportedException();
}
