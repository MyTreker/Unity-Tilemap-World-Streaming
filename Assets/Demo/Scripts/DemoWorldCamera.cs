using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace WorldStreamingDemo
{
    /// <summary>
    /// XY 正交地图的相机交互，处理拖拽、惯性和缩放。
    /// </summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(-100)]
    public sealed class DemoWorldCamera : MonoBehaviour
    {
        [SerializeField] Rect worldBounds = new Rect(0, 0, 160, 160);
        [SerializeField, Min(0.01f)] float minZoom = 6f;
        [SerializeField, Min(0.01f)] float maxZoom = 80f;
        [SerializeField, Min(0f)] float keyboardSpeed = 1.4f;
        [SerializeField, Min(0f)] float wheelSensitivity = 0.12f;
        [SerializeField, Min(0.01f)] float inertiaDamping = 7f;
        [SerializeField, Min(0.01f)] float reboundTime = 0.18f;
        [SerializeField, Range(0f, 0.5f)] float overscrollFraction = 0.15f;
        [SerializeField, Min(0f)] float dragThresholdPixels = 6f;

        Camera _camera;
        Vector2 _velocity;
        Vector2 _reboundVelocity;
        Vector2 _pressPosition;
        Vector2 _lastPointer;
        bool _pressed;
        bool _dragged;
        bool _pinching;
        bool _touchSequence;
        int _fingerId = -1;
        int _pinchFingerA = -1;
        int _pinchFingerB = -1;
        float _pinchDistance;
        Vector2 _pinchCenter;

        float _animationTime;
        float _animationDuration;
        float _startZoom;
        float _endZoom;
        Vector2 _startCenter;
        Vector2 _endCenter;
        Action _onArrived;

        Vector2 _reportedCenter;
        float _reportedZoom;
        float _reportedAspect;

        /// <summary>调用方可以指定屏幕上的输入屏蔽区域，例如演示面板。</summary>
        public Func<Vector2, bool> IsInputBlocked { get; set; }
        public event Action<Vector2> MapClicked;
        public event Action<Vector2, float> ViewChanged;
        public bool IsDragging => _pressed && _dragged;
        public bool IsAutoMoving => _animationDuration > 0f;
        public bool IsInteracting => _pressed || _pinching || IsAutoMoving || _velocity.sqrMagnitude > 0.001f ||
            (ViewCenter - ClampCenter(ViewCenter)).sqrMagnitude > 0.000001f;
        public Vector2 ViewCenter => new Vector2(transform.position.x, transform.position.y);
        public float Zoom => Camera.orthographicSize;
        Camera Camera => _camera != null ? _camera : (_camera = GetComponent<Camera>());

        void Awake()
        {
            if (!Camera.orthographic || Quaternion.Angle(transform.rotation, Quaternion.identity) > 0.01f)
            {
                Debug.LogError("DemoWorldCamera requires an unrotated orthographic camera on the XY plane.", this);
                enabled = false;
            }
        }

        public void Configure(Rect bounds, float minimumZoom = 6f, float maximumZoom = 80f)
        {
            worldBounds = bounds;
            minZoom = Mathf.Max(0.01f, minimumZoom);
            maxZoom = Mathf.Max(minZoom, maximumZoom);
            StopMotion();
            Camera.orthographicSize = Mathf.Clamp(Zoom, minZoom, maxZoom);
            SetCenter(ClampCenter(ViewCenter));
        }

        /// <summary>平滑移动到世界坐标，时长以秒计。输入会取消移动。</summary>
        public void FlyTo(Vector2 center, float size, float duration = 0.6f, Action onArrived = null)
        {
            StopMotion();
            _startCenter = ViewCenter;
            _startZoom = Zoom;
            _endZoom = Mathf.Clamp(size, minZoom, maxZoom);
            _endCenter = ClampCenter(center, _endZoom);
            if (duration <= 0f)
            {
                Camera.orthographicSize = _endZoom;
                SetCenter(_endCenter);
                onArrived?.Invoke();
                return;
            }
            _animationDuration = duration;
            _animationTime = 0f;
            _onArrived = onArrived;
        }

        public void MoveTo(Vector2 center, float duration = 0.6f, Action onArrived = null)
            => FlyTo(center, Zoom, duration, onArrived);

        public void ShowWholeMap(float duration = 0.6f)
        {
            float size = Mathf.Max(worldBounds.height * 0.5f, worldBounds.width * 0.5f / Camera.aspect);
            // Recompute after resizing the Game view or changing device orientation.
            maxZoom = Mathf.Max(maxZoom, size);
            FlyTo(worldBounds.center, size, duration);
        }

        public void StopMotion()
        {
            _velocity = _reboundVelocity = Vector2.zero;
            _pressed = _dragged = _pinching = _touchSequence = false;
            _fingerId = -1;
            _animationDuration = 0f;
            _onArrived = null;
        }

        public bool TryScreenToMap(Vector2 screen, out Vector2 point)
        {
            var ray = Camera.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.forward, Vector3.zero);
            if (plane.Raycast(ray, out float distance))
            {
                var hit = ray.GetPoint(distance);
                point = new Vector2(hit.x, hit.y);
                return true;
            }
            point = default;
            return false;
        }

        /// <summary>以光标下的世界坐标为缩放中心，并按地图边界限制视口。</summary>
        public void SetZoomAtScreenPoint(float size, Vector2 screen)
        {
            if (!TryScreenToMap(screen, out var before))
                return;
            _animationDuration = 0f;
            _onArrived = null;
            _velocity = _reboundVelocity = Vector2.zero;
            Camera.orthographicSize = Mathf.Clamp(size, minZoom, maxZoom);
            if (TryScreenToMap(screen, out var after))
                SetCenter(ViewCenter + before - after);
            SetCenter(ClampCenter(ViewCenter));
        }

        public Vector2 ClampCenter(Vector2 center) => ClampCenter(center, Zoom);

        Vector2 ClampCenter(Vector2 center, float size)
        {
            float halfWidth = size * Camera.aspect;
            center.x = worldBounds.width <= halfWidth * 2f ? worldBounds.center.x
                : Mathf.Clamp(center.x, worldBounds.xMin + halfWidth, worldBounds.xMax - halfWidth);
            center.y = worldBounds.height <= size * 2f ? worldBounds.center.y
                : Mathf.Clamp(center.y, worldBounds.yMin + size, worldBounds.yMax - size);
            return center;
        }

        bool Blocked(Vector2 screen, int finger = -1) =>
            !Camera.pixelRect.Contains(screen) || (IsInputBlocked?.Invoke(screen) ?? false) ||
            (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(finger));

        void Update()
        {
            if (!Camera.enabled)
            {
                StopMotion();
                return;
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (Input.touchCount > 0)
                ReadTouches(dt);
            else if (_touchSequence)
            {
                // Do not turn Unity's simulated mouse events into a second map gesture.
                _touchSequence = _pressed = _pinching = false;
                _fingerId = -1;
            }
            else
                ReadMouse(dt);

            if (!_pressed && !_pinching && !Blocked(Input.mousePosition))
            {
                Vector2 direction = Vector2.zero;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
                    direction.x--;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
                    direction.x++;
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
                    direction.y--;
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
                    direction.y++;
                if (direction.sqrMagnitude > 0f)
                {
                    StopMotion();
                    SetCenter(ClampCenter(ViewCenter + direction.normalized * (Zoom * keyboardSpeed * dt)));
                }
            }

            if (IsAutoMoving)
            {
                _animationTime += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_animationTime / _animationDuration);
                float eased = t * t * (3f - 2f * t);
                Camera.orthographicSize = Mathf.Lerp(_startZoom, _endZoom, eased);
                SetCenter(ClampCenter(Vector2.Lerp(_startCenter, _endCenter, eased)));
                if (t >= 1f)
                {
                    _animationDuration = 0f;
                    var callback = _onArrived;
                    _onArrived = null;
                    callback?.Invoke();
                }
            }
            else if (!_pressed && !_pinching)
                TickInertia(dt);

            if (ViewCenter != _reportedCenter || !Mathf.Approximately(Zoom, _reportedZoom) ||
                !Mathf.Approximately(Camera.aspect, _reportedAspect))
            {
                _reportedCenter = ViewCenter;
                _reportedZoom = Zoom;
                _reportedAspect = Camera.aspect;
                ViewChanged?.Invoke(ViewCenter, Zoom);
            }
        }

        void ReadMouse(float dt)
        {
            Vector2 pointer = Input.mousePosition;
            if (Input.GetMouseButtonDown(0) && !Blocked(pointer))
                BeginDrag(pointer);
            if (_pressed && Input.GetMouseButton(0))
                Drag(pointer, dt);
            if (_pressed && Input.GetMouseButtonUp(0))
                EndDrag(pointer, !Blocked(pointer));
            if (!Blocked(pointer) && Mathf.Abs(Input.mouseScrollDelta.y) > 0.001f)
            {
                _pressed = false;
                SetZoomAtScreenPoint(Zoom * Mathf.Exp(-Input.mouseScrollDelta.y * wheelSensitivity), pointer);
            }
        }

        void ReadTouches(float dt)
        {
            _touchSequence = true;
            if (Input.touchCount >= 2)
            {
                var a = Input.GetTouch(0);
                var b = Input.GetTouch(1);
                if (a.phase == TouchPhase.Ended || a.phase == TouchPhase.Canceled ||
                    b.phase == TouchPhase.Ended || b.phase == TouchPhase.Canceled)
                {
                    _pinching = _pressed = false;
                    _fingerId = -1;
                    return;
                }
                // Only an accepted map gesture may transition into a pinch. UI-origin touches stay rejected.
                bool freshPair = a.phase == TouchPhase.Began && b.phase == TouchPhase.Began;
                if (!_pinching && !freshPair && (!_pressed || a.fingerId != _fingerId && b.fingerId != _fingerId))
                    return;
                if (Blocked(a.position, a.fingerId) || Blocked(b.position, b.fingerId))
                {
                    _pressed = _pinching = false;
                    _fingerId = -1;
                    _velocity = Vector2.zero;
                    return;
                }
                Vector2 center = (a.position + b.position) * 0.5f;
                float distance = Vector2.Distance(a.position, b.position);
                if (_pinching && _pinchFingerA == a.fingerId && _pinchFingerB == b.fingerId &&
                    distance > 1f && _pinchDistance > 1f)
                {
                    if (TryScreenToMap(_pinchCenter, out var previous) && TryScreenToMap(center, out var current))
                        SetCenter(ViewCenter + previous - current);
                    SetZoomAtScreenPoint(Zoom * _pinchDistance / distance, center);
                }
                else
                {
                    _animationDuration = 0f;
                    _onArrived = null;
                    _velocity = Vector2.zero;
                }
                _pressed = false;
                _pinching = true;
                _pinchFingerA = a.fingerId;
                _pinchFingerB = b.fingerId;
                _pinchDistance = distance;
                _pinchCenter = center;
                return;
            }
            var touch = Input.GetTouch(0);
            if (_pinching)
            {
                _pinching = false;
                _pressed = false;
                _fingerId = -1;
                // Require a fresh gesture after pinch, preventing an accidental map click or fling.
            }
            if (touch.phase == TouchPhase.Began && !Blocked(touch.position, touch.fingerId))
            {
                BeginDrag(touch.position);
                _touchSequence = true;
                _fingerId = touch.fingerId;
            }
            if (!_pressed || touch.fingerId != _fingerId)
                return;
            if (touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary)
                Drag(touch.position, dt);
            if (touch.phase == TouchPhase.Ended)
                EndDrag(touch.position, !Blocked(touch.position, touch.fingerId));
            if (touch.phase == TouchPhase.Canceled)
            {
                _pressed = false;
                _velocity = Vector2.zero;
            }
        }

        void BeginDrag(Vector2 screen)
        {
            StopMotion();
            _pressed = true;
            _pressPosition = _lastPointer = screen;
        }

        void Drag(Vector2 screen, float dt)
        {
            if (!_dragged && Vector2.Distance(screen, _pressPosition) >= dragThresholdPixels)
                _dragged = true;
            if (_dragged && TryScreenToMap(_lastPointer, out var previous) && TryScreenToMap(screen, out var current))
            {
                Vector2 before = ViewCenter;
                float limit = Mathf.Max(0.001f, Zoom * overscrollFraction);
                Vector2 oldExcess = before - ClampCenter(before);
                // Recover the uncompressed drag coordinate so a stationary finger never creeps inward.
                Vector2 rawBefore = before + new Vector2(Unrubber(oldExcess.x, limit), Unrubber(oldExcess.y, limit)) - oldExcess;
                Vector2 requested = rawBefore + previous - current;
                Vector2 clamped = ClampCenter(requested);
                Vector2 excess = requested - clamped;
                // Bounded rubber band: continuous at the edge and increasingly resistant outside it.
                Vector2 rubber = new Vector2(limit * excess.x / (limit + Mathf.Abs(excess.x)),
                    limit * excess.y / (limit + Mathf.Abs(excess.y)));
                SetCenter(overscrollFraction > 0f ? clamped + rubber : clamped);
                _velocity = Vector2.Lerp(_velocity, (ViewCenter - before) / Mathf.Max(dt, 0.001f),
                    1f - Mathf.Exp(-20f * dt));
            }
            _lastPointer = screen;
        }

        static float Unrubber(float value, float limit) =>
            limit * value / Mathf.Max(0.0001f, limit - Mathf.Abs(value));

        void EndDrag(Vector2 screen, bool allowClick)
        {
            _pressed = false;
            if (!_dragged && allowClick && Vector2.Distance(screen, _pressPosition) < dragThresholdPixels &&
                TryScreenToMap(screen, out var point) && worldBounds.Contains(point))
                MapClicked?.Invoke(point);
        }

        void TickInertia(float dt)
        {
            Vector2 center = ViewCenter;
            Vector2 target = ClampCenter(center);
            if ((target - center).sqrMagnitude > 0.000001f)
            {
                _velocity = Vector2.zero;
                center = Vector2.SmoothDamp(center, target, ref _reboundVelocity, reboundTime, Mathf.Infinity, dt);
                if ((target - center).sqrMagnitude < 0.000001f)
                    center = target;
                SetCenter(center);
            }
            else
            {
                _reboundVelocity = Vector2.zero;
                float decay = Mathf.Exp(-inertiaDamping * dt);
                SetCenter(ClampCenter(center + _velocity * ((1f - decay) / inertiaDamping)));
                _velocity *= decay;
                if (_velocity.sqrMagnitude < 0.001f)
                    _velocity = Vector2.zero;
            }
        }

        void SetCenter(Vector2 center) => transform.position = new Vector3(center.x, center.y, transform.position.z);
        void OnDisable() => StopMotion();
        void OnApplicationFocus(bool focused)
        {
            if (!focused)
                StopMotion();
        }
        void OnApplicationPause(bool paused)
        {
            if (paused)
                StopMotion();
        }
        void OnValidate()
        {
            minZoom = Mathf.Max(0.01f, minZoom);
            maxZoom = Mathf.Max(minZoom, maxZoom);
            inertiaDamping = Mathf.Max(0.01f, inertiaDamping);
            reboundTime = Mathf.Max(0.01f, reboundTime);
            worldBounds.width = Mathf.Max(0.01f, worldBounds.width);
            worldBounds.height = Mathf.Max(0.01f, worldBounds.height);
        }
    }
}
