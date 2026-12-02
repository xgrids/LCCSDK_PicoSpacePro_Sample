// 用 LCCManager.RaycastMesh 驱动 XRI 抛物线传送。
// 改编自 PortalPark 的 LccTeleportInteractor，移除 CoreServices 依赖。
//
// 挂在 Teleport Interactor 同一个物体上，复用 XRRayInteractor 上配置好的
// 抛物线参数（velocity / acceleration / additionalGroundHeight / additionalFlightTime），
// 自己采样曲线，逐段调用 RaycastMesh 求第一个命中点；命中面坡度合格即为有效落点。
// XRInteractorLineVisual 只认 Physics 命中，运行时将其关闭，
// 由本组件按它的颜色/线宽配置绘制曲线。

using LCCCore;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(XRRayInteractor))]
public class LccTeleportInteractor : MonoBehaviour
{
    #region Serialized Fields

    [Header("引用")]
    [Tooltip("LCC 渲染器，用于获取 LCCManager 和判断加载/碰撞状态")]
    [SerializeField] private LCCRenderer m_LccRenderer;

    [Tooltip("传送提供器，留空则自动查找")]
    [SerializeField] private TeleportationProvider m_TeleportProvider;

    [Tooltip("XR Origin，留空则自动查找")]
    [SerializeField] private XROrigin m_XROrigin;

    [Header("落点判定")]
    [Tooltip("可落脚的最大坡度（与竖直向上的夹角，度）")]
    [Range(0f, 90f)]
    [SerializeField] private float m_MaxSlopeAngle = 35f;

    [Tooltip("抛物线采样段数，每段调用一次 RaycastMesh")]
    [Range(4, 50)]
    [SerializeField] private int m_SampleCount = 20;

    [Header("显示")]
    [Tooltip("落点准星预制体。留空则沿用 XRInteractorLineVisual 上配置的 Reticle")]
    [SerializeField] private GameObject m_ReticlePrefab;

    #endregion

    #region Constants

    private const float EPSILON = 1e-4f;
    // RaycastMesh 返回的 normal 未归一化（模长约 0.1~0.3），判零阈值需远小于 EPSILON
    private const float NORMAL_EPSILON = 1e-12f;

    #endregion

    #region Private Fields

    private XRRayInteractor m_RayInteractor;
    private XRInteractorLineVisual m_LineVisual;
    private LineRenderer m_LineRenderer;
    private GameObject m_Reticle;

    private Gradient m_ValidGradient;
    private Gradient m_InvalidGradient;

    private Vector3[] m_Points;
    private int m_PointCount;

    private bool m_HasTarget;
    private Vector3 m_TargetPosition;
    private Vector3 m_TargetUp = Vector3.up;
    private bool m_WasSelectPerformed;

    private bool m_Allowed;
    // 不允许传送时按下的摇杆，等松开后重新按下才生效
    private bool m_BlockUntilRelease;

    #endregion

    #region Unity Lifecycle

    private void Awake()
    {
        m_RayInteractor = GetComponent<XRRayInteractor>();
        m_LineVisual = GetComponent<XRInteractorLineVisual>();
        m_LineRenderer = GetComponent<LineRenderer>();

        if (m_TeleportProvider == null)
            m_TeleportProvider = FindFirstObjectByType<TeleportationProvider>();
        if (m_XROrigin == null)
            m_XROrigin = FindFirstObjectByType<XROrigin>();

        SetupVisuals();
        m_Points = new Vector3[m_SampleCount + 1];
    }

    private void OnEnable()
    {
        m_HasTarget = false;
        m_WasSelectPerformed = false;
        m_BlockUntilRelease = false;
        m_Allowed = false;
        m_PointCount = 0;

        if (m_LineRenderer != null)
        {
            m_LineRenderer.positionCount = 0;
            m_LineRenderer.enabled = true;
        }
    }

    private void OnDisable()
    {
        m_HasTarget = false;
        m_WasSelectPerformed = false;

        if (m_LineRenderer != null)
            m_LineRenderer.enabled = false;
        if (m_Reticle != null)
            m_Reticle.SetActive(false);
    }

    private void OnDestroy()
    {
        if (m_Reticle != null)
            Destroy(m_Reticle);
    }

    // 检测"松开摇杆"时传送。必须早于 ControllerInputActionManager.Update
    private void Update()
    {
        bool _performed = m_RayInteractor.selectInput.ReadIsPerformed();
        bool _allowed = IsTeleportAllowed();

        if (!_performed)
            m_BlockUntilRelease = false;
        else if (!_allowed)
            m_BlockUntilRelease = true;

        if (m_Allowed && _allowed && m_WasSelectPerformed && !_performed && m_HasTarget)
            Teleport();

        m_Allowed = _allowed && !m_BlockUntilRelease;
        m_WasSelectPerformed = _performed;
    }

    // 曲线放在 LateUpdate 里算：控制器位姿已在 Update 中更新完
    private void LateUpdate()
    {
        if (m_Allowed)
            UpdateCurve();
        else
        {
            m_HasTarget = false;
            m_PointCount = 0;
        }
        UpdateVisuals();
    }

    #endregion

    #region Curve

    // 按 XRRayInteractor 的抛物线参数采样曲线，逐段 RaycastMesh，截断到第一个命中点
    private void UpdateCurve()
    {
        m_HasTarget = false;

        if (m_Points == null || m_Points.Length != m_SampleCount + 1)
            m_Points = new Vector3[m_SampleCount + 1];

        Transform _rayOrigin = m_RayInteractor.rayOriginTransform != null
            ? m_RayInteractor.rayOriginTransform
            : transform;
        Vector3 _origin = _rayOrigin.position;
        Vector3 _direction = _rayOrigin.forward;

        Vector3 _up;
        float _groundHeight;
        GetReferenceFrame(out _up, out _groundHeight);

        if (m_RayInteractor.lineType == XRRayInteractor.LineType.ProjectileCurve)
            SampleProjectile(_origin, _direction, _up, _groundHeight);
        else
            SampleStraight(_origin, _direction);

        LCCManager _manager = m_LccRenderer != null ? m_LccRenderer.Manager : null;
        if (_manager == null) return;

        for (int i = 1; i < m_PointCount; i++)
        {
            Vector3 _from = m_Points[i - 1];
            Vector3 _segment = m_Points[i] - _from;
            float _length = _segment.magnitude;
            if (_length < EPSILON) continue;

            HitResult _hit;
            Bounds _bounds;
            if (!_manager.RaycastMesh(new Ray(_from, _segment / _length), out _hit, out _bounds, _length))
                continue;

            if (!_hit.isHit || (_hit.hitPos - _from).sqrMagnitude > _length * _length + EPSILON)
                continue;

            m_Points[i] = _hit.hitPos;
            m_PointCount = i + 1;
            m_HasTarget = IsValidSurface(_hit.normal, _segment, _up);
            m_TargetPosition = _hit.hitPos;
            m_TargetUp = _up;
            return;
        }
    }

    // 与 XRRayInteractor 相同的抛物线采样
    private void SampleProjectile(Vector3 _origin, Vector3 _direction, Vector3 _up, float _groundHeight)
    {
        float _speed = m_RayInteractor.velocity;
        float _gravity = m_RayInteractor.acceleration;
        Vector3 _velocity = _direction * _speed;

        float _flightTime;
        if (_gravity < EPSILON)
        {
            _flightTime = m_RayInteractor.maxRaycastDistance / Mathf.Max(_speed, EPSILON);
        }
        else
        {
            float _vy = Vector3.Dot(_velocity, _up);
            float _height = Mathf.Max(0f, Vector3.Dot(_origin, _up) - _groundHeight);
            _flightTime = (_vy + Mathf.Sqrt(_vy * _vy + 2f * _gravity * _height)) / _gravity;
            _flightTime += m_RayInteractor.additionalFlightTime;
        }

        Vector3 _accel = -_up * _gravity;
        for (int i = 0; i <= m_SampleCount; i++)
        {
            float _t = _flightTime * i / m_SampleCount;
            m_Points[i] = _origin + _velocity * _t + 0.5f * _accel * _t * _t;
        }

        m_PointCount = m_SampleCount + 1;
    }

    private void SampleStraight(Vector3 _origin, Vector3 _direction)
    {
        m_Points[0] = _origin;
        m_Points[1] = _origin + _direction * m_RayInteractor.maxRaycastDistance;
        m_PointCount = 2;
    }

    // 法线可能朝里，先翻到迎着射线的一侧再算坡度
    private bool IsValidSurface(Vector3 _normal, Vector3 _rayDirection, Vector3 _up)
    {
        if (_normal.sqrMagnitude < NORMAL_EPSILON) return false;

        _normal.Normalize();
        if (Vector3.Dot(_normal, _rayDirection) > 0f)
            _normal = -_normal;

        return Vector3.Angle(_normal, _up) <= m_MaxSlopeAngle;
    }

    // 参考系与 XRRayInteractor 一致：优先 referenceFrame，否则用 XR Origin 的脚底
    private void GetReferenceFrame(out Vector3 _up, out float _groundHeight)
    {
        Transform _frame = m_RayInteractor.referenceFrame;
        if (_frame == null && m_XROrigin != null)
        {
            _frame = m_XROrigin.Origin != null ? m_XROrigin.Origin.transform : m_XROrigin.transform;
        }

        _up = _frame != null ? _frame.up : Vector3.up;
        float _base = _frame != null ? Vector3.Dot(_frame.position, _up) : 0f;
        _groundHeight = _base - m_RayInteractor.additionalGroundHeight;
    }

    #endregion

    #region Visuals

    // 接管 XRInteractorLineVisual：拷贝颜色、线宽后关闭它
    private void SetupVisuals()
    {
        GameObject _reticleSource = m_ReticlePrefab;

        if (m_LineVisual != null)
        {
            m_ValidGradient = m_LineVisual.validColorGradient;
            m_InvalidGradient = m_LineVisual.invalidColorGradient;

            if (m_LineRenderer != null)
            {
                m_LineRenderer.widthMultiplier = m_LineVisual.lineWidth;
                m_LineRenderer.widthCurve = m_LineVisual.widthCurve;
            }

            if (_reticleSource == null)
                _reticleSource = m_LineVisual.reticle;

            m_LineVisual.enabled = false;
        }

        if (m_LineRenderer != null)
            m_LineRenderer.useWorldSpace = true;

        if (_reticleSource != null)
        {
            m_Reticle = Instantiate(_reticleSource);
            m_Reticle.name = name + " LCC Reticle";
            m_Reticle.SetActive(false);
        }
    }

    private void UpdateVisuals()
    {
        if (m_LineRenderer != null)
        {
            m_LineRenderer.positionCount = m_PointCount;
            m_LineRenderer.SetPositions(m_Points);

            Gradient _gradient = m_HasTarget ? m_ValidGradient : m_InvalidGradient;
            if (_gradient != null)
                m_LineRenderer.colorGradient = _gradient;
        }

        if (m_Reticle == null) return;

        m_Reticle.SetActive(m_HasTarget);
        if (!m_HasTarget) return;

        Vector3 _forward = Vector3.ProjectOnPlane(m_Points[m_PointCount - 1] - m_Points[0], m_TargetUp);
        if (_forward.sqrMagnitude < EPSILON)
            _forward = Vector3.ProjectOnPlane(Vector3.forward, m_TargetUp);

        m_Reticle.transform.SetPositionAndRotation(m_TargetPosition,
            Quaternion.LookRotation(_forward.normalized, m_TargetUp));
    }

    #endregion

    #region Teleport

    // LCC 场景已加载且带碰撞网格时允许传送
    private bool IsTeleportAllowed()
    {
        if (m_LccRenderer == null || !m_LccRenderer.IsLoaded || !m_LccRenderer.HasCollision)
            return false;
        if (m_LccRenderer.Manager == null || m_TeleportProvider == null)
            return false;
        return true;
    }

    private void Teleport()
    {
        if (m_TeleportProvider == null) return;

        var _request = new TeleportRequest
        {
            destinationPosition = m_TargetPosition,
            destinationRotation = Quaternion.identity,
            matchOrientation = MatchOrientation.WorldSpaceUp,
        };

        m_TeleportProvider.QueueTeleportRequest(_request);
    }

    #endregion
}
