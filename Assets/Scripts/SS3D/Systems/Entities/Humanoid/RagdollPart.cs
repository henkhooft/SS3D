using FishNet.Component.Transforming;
using UnityEngine;

/// <summary>
/// Component, that identifies GameObjects that are parts of a ragdoll
/// </summary>
[RequireComponent(typeof(Collider), typeof(Rigidbody), typeof(NetworkTransform))]
[System.Diagnostics.CodeAnalysis.SuppressMessage("SS3D", "SS3D0006:Body state goes through the body timeline", Justification = "The bone NetworkTransforms body network state Phase 1 replaces with RagdollPoseSync.")]
public class RagdollPart : MonoBehaviour
{
    
}
