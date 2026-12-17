using UnityEngine;

// Background traffic: a ship flies across the skyline, bobs a little and wraps around at the edge.
// Uses unscaled time so it keeps moving on the menu and while paused. Visual only.
public class FlyBy : MonoBehaviour
{
    public float speed = 3f;          // along +X of the world; negative = right to left
    public float wrapX = 45f;
    public float bobHeight = 0.4f;
    public float bobSpeed = 0.8f;

    Vector3 start;
    float phase;

    void Awake()
    {
        start = transform.position;
        phase = start.x * 0.37f;
    }

    void Update()
    {
        float t = Time.unscaledTime;
        var p = transform.position;
        p.x += speed * Time.unscaledDeltaTime;
        if (p.x > wrapX) p.x -= 2f * wrapX;
        else if (p.x < -wrapX) p.x += 2f * wrapX;
        p.y = start.y + bobHeight * Mathf.Sin(t * bobSpeed + phase);
        transform.position = p;
    }
}
