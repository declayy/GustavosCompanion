using UnityEngine;

/// Mouse-driven orbit camera around the loaded character.
public class OrbitController : MonoBehaviour
{
    [Header("Target")]
    public Transform target;

    [Header("Settings")]
    public float distance     = 2.8f;
    public float orbitSpeed   = 180f;
    public float zoomSpeed    = 2f;
    public float minDistance  = 0.4f;
    public float maxDistance  = 8f;
    public float minPitch     = -20f;
    public float maxPitch     = 70f;
    public float damping      = 8f;

    float _yaw;
    float _pitch = 15f;
    float _targetDist;
    float _yawTarget;
    float _pitchTarget;

    void Start()
    {
        _targetDist  = distance;
        _yawTarget   = _yaw;
        _pitchTarget = _pitch;
    }

    public void SetTarget(Transform t, float dist)
    {
        target = t;
        _targetDist = dist;
        distance    = dist;
    }

    void LateUpdate()
    {
        // Left- or right-mouse drag to orbit
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
        {
            _yawTarget   += Input.GetAxis("Mouse X") * orbitSpeed * Time.deltaTime;
            _pitchTarget -= Input.GetAxis("Mouse Y") * orbitSpeed * Time.deltaTime;
            _pitchTarget  = Mathf.Clamp(_pitchTarget, minPitch, maxPitch);
        }

        // Scroll to zoom
        float scroll = Input.GetAxis("Mouse ScrollWheel");
        _targetDist -= scroll * zoomSpeed;
        _targetDist  = Mathf.Clamp(_targetDist, minDistance, maxDistance);

        // Smooth
        _yaw      = Mathf.LerpAngle(_yaw,   _yawTarget,   Time.deltaTime * damping);
        _pitch    = Mathf.Lerp(_pitch,       _pitchTarget, Time.deltaTime * damping);
        distance  = Mathf.Lerp(distance,     _targetDist,  Time.deltaTime * damping);

        if (target == null) return;

        var rot = Quaternion.Euler(_pitch, _yaw, 0f);
        transform.position = target.position - rot * new Vector3(0, 0, distance);
        transform.LookAt(target.position);
    }

    public void ResetView()
    {
        _yawTarget   = 0f;
        _pitchTarget = 15f;
        _targetDist  = distance;
    }
}
