using UnityEngine;
using UnityEngine.EventSystems;

namespace LingChong.Gameplay
{
    /// <summary>
    /// Pointer drag bridge attached to LeftStickBase and RightStickBase in MainGame.unity
    /// (separate file matching class name for Unity Player serialization).
    /// </summary>
    public sealed class VirtualStickDragHandler : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        [SerializeField] private MobileDualStickHUD hud;
        [SerializeField] private bool isRightFireStick;

        private RectTransform _rt;

        private void Awake() => _rt = GetComponent<RectTransform>();

        public void OnPointerDown(PointerEventData eventData) => DispatchDrag(eventData);
        public void OnDrag(PointerEventData eventData) => DispatchDrag(eventData);

        public void OnPointerUp(PointerEventData eventData)
        {
            if (hud == null) return;
            if (isRightFireStick) hud.OnRightStickRelease();
            else hud.OnLeftStickRelease();
        }

        private void DispatchDrag(PointerEventData eventData)
        {
            if (hud == null || _rt == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_rt, eventData.position, eventData.pressEventCamera, out var localPt))
                return;
            if (isRightFireStick) hud.OnRightStickDrag(localPt);
            else hud.OnLeftStickDrag(localPt);
        }
    }
}
