// Mouse and keyboard, turned into orders for the board and movements of the camera.
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Aetherfall.View
{
    public sealed class MovementInputController : MonoBehaviour
    {
        const float DragPixels = 6;

        public TabletopBoard board;
        /// <summary>Screen areas the HUD owns; the pointer does nothing to the board over them.</summary>
        public System.Func<Vector2, bool> covered;
        /// <summary>While this answers yes, keys belong to the HUD.</summary>
        public System.Func<bool> typing;

        int button = -1;
        Vector2 pressed, last;
        bool dragged;

        void Update() => Read();

        /// <summary>Act on the current state of the mouse and keyboard.</summary>
        public void Read()
        {
            if (board == null || board.Store == null) return;
            var mouse = Mouse.current;
            var keys = Keyboard.current;
            if (keys != null) Keys(keys);
            if (mouse != null) Pointer(mouse, keys);
        }

        static float Axis(bool negative, bool positive) => (positive ? 1 : 0) - (negative ? 1 : 0);

        void Keys(Keyboard k)
        {
            var rig = board.Rig;
            // a text box or a dialog has the keyboard
            if (typing != null && typing()) { rig.Turn = 0; rig.Pan = Vector2.zero; return; }
            rig.Turn = Axis(k.qKey.isPressed, k.eKey.isPressed);
            rig.Pan = new Vector2(Axis(k.aKey.isPressed || k.leftArrowKey.isPressed, k.dKey.isPressed || k.rightArrowKey.isPressed),
                Axis(k.sKey.isPressed || k.downArrowKey.isPressed, k.wKey.isPressed || k.upArrowKey.isPressed));
            if (k.escapeKey.wasPressedThisFrame) board.Cancel();
            if (k.gKey.wasPressedThisFrame || k.f3Key.wasPressedThisFrame && k.shiftKey.isPressed) board.Room.ShowGrid(!board.Room.GridVisible);
            if (k.spaceKey.wasPressedThisFrame) board.EndTurn();
            if (k.vKey.wasPressedThisFrame) board.ShowCones = !board.ShowCones;
            if (k.hKey.wasPressedThisFrame) board.CommonAction(k.shiftKey.isPressed ? "group_hide" : "hide");
            if (k.jKey.wasPressedThisFrame) board.CommonAction("jump");
            if (k.fKey.wasPressedThisFrame && board.Token(board.Selected) is TokenView t) rig.Focus(t.Position);
            if (k.enterKey.wasPressedThisFrame) board.FirePicks();
        }

        static ButtonControl Button(Mouse m, int index) => index == 0 ? m.leftButton : index == 1 ? m.rightButton : m.middleButton;

        void Pointer(Mouse mouse, Keyboard keys)
        {
            var at = mouse.position.ReadValue();
            var overHud = covered != null && covered(at);
            var wheel = mouse.scroll.ReadValue().y;
            if (wheel != 0 && !overHud) board.Rig.ZoomBy(wheel > 0 ? 1.1f : 0.9f);

            if (button < 0 && !overHud)
                for (var i = 0; i < 3; i++)
                    if (Button(mouse, i).wasPressedThisFrame) { button = i; pressed = last = at; dragged = false; break; }

            if (button >= 0)
            {
                if (!dragged && Vector2.Distance(at, pressed) > DragPixels) dragged = true;
                if (dragged)
                {
                    var d = at - last;
                    // screen y runs up here; the camera speaks in pixels running down
                    if (button == 0) board.Rig.PanPixels(d.x, -d.y);
                    else board.Rig.Orbit(d.x, -d.y);
                }
                last = at;
                if (Button(mouse, button).wasReleasedThisFrame || !Button(mouse, button).isPressed)
                {
                    var released = button;
                    button = -1;
                    if (dragged) return;
                    board.Hover(board.Rig.Camera.ScreenPointToRay(at));
                    if (released == 1 && keys != null && keys.altKey.isPressed) Ping(at, keys.ctrlKey.isPressed ? "hold" : keys.shiftKey.isPressed ? "danger" : null);
                    else if (released == 0) board.Click(keys != null && keys.shiftKey.isPressed);
                    return;
                }
            }

            if (dragged && button >= 0) return;
            if (overHud || at.x < 0 || at.y < 0 || at.x > board.Rig.Camera.pixelWidth || at.y > board.Rig.Camera.pixelHeight) board.Unhover();
            else board.Hover(board.Rig.Camera.ScreenPointToRay(at));
        }

        /// <summary>Alt+Right-click marks a spot: look, attack or danger by what is there. With Shift: danger. With Ctrl: hold.</summary>
        void Ping(Vector2 at, string kind)
        {
            if (board.Rig.Floor(at, out var point)) board.Ping(Coords.Position(point), kind);
        }
    }
}
