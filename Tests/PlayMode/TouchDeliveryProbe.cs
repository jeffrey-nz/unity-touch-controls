using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace ArcadeControls.Tests
{
    /// <summary>
    /// Does an injected touch reach <c>EnhancedTouch.activeTouches</c> at all?
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A probe, not a feature test, and it exists because guessing was costing
    /// more than measuring.</b> Nine wiring tests read zero in EditMode and read zero
    /// again in PlayMode, and those two results have completely different causes —
    /// the harness failing to deliver a touch, or the module failing to read one. The
    /// second would mean the controls do not work on a phone at all.
    /// </para>
    /// <para>
    /// This asks the one question that separates them, of the input system alone,
    /// with no <c>TouchSticks</c> anywhere in it. If this passes, the delivery is
    /// fine and the module is at fault. If it fails, the module has never been under
    /// test and nothing has been learned about it either way.
    /// </para>
    /// <para>
    /// This is the technique the ship's own board keeps rediscovering: when a surface
    /// looks wrong, get a number for it before photographing it a second time.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TouchDeliveryProbe : InputTestFixture
    {
        [UnityTest]
        public IEnumerator AnInjectedTouchArrivesInActiveTouches()
        {
            Touchscreen screen = InputSystem.AddDevice<Touchscreen>();
            EnhancedTouchSupport.Enable();
            yield return null;

            Debug.Log($"[probe] enhanced touch enabled: {EnhancedTouchSupport.enabled}, "
                    + $"screen null: {Touchscreen.current == null}");

            BeginTouch(1, new Vector2(100f, 200f), screen: screen);
            yield return null;

            Debug.Log($"[probe] after BeginTouch: activeTouches={ETouch.activeTouches.Count}, "
                    + $"device touches[0].isInProgress="
                    + $"{screen.touches[0].isInProgress}, "
                    + $"primary phase={screen.primaryTouch.phase.ReadValue()}");

            MoveTouch(1, new Vector2(160f, 200f), screen: screen);
            yield return null;

            Debug.Log($"[probe] after MoveTouch:  activeTouches={ETouch.activeTouches.Count}, "
                    + $"primary pos={screen.primaryTouch.position.ReadValue()}");

            foreach (ETouch t in ETouch.activeTouches)
            {
                Debug.Log($"[probe] touch id={t.touchId} phase={t.phase} at={t.screenPosition}");
            }

            Assert.Greater(ETouch.activeTouches.Count, 0,
                           "an injected touch must reach EnhancedTouch, or nothing above it "
                         + "has ever been under test");

            //[[ AND NOW THE SAME FINGER THROUGH THE MODULE, because the delivery
            //   passing and the module reading zero is the interesting case and the
            //   one the wiring tests are in. Logged rather than asserted: this probe
            //   answers "where does it stop", and a second failing assertion here
            //   would only repeat what the wiring tests already say. ]]
            Debug.Log($"[probe] Screen {Screen.width}x{Screen.height} dpi={Screen.dpi} "
                    + $"halfway={Screen.width * 0.5f}");

            var root = new UnityEngine.UIElements.VisualElement();
            root.style.width = Screen.width;
            root.style.height = Screen.height;
            var sticks = new TouchSticks(root, null, 0.12f, TouchSticks.LookStyle.Drag);

            EndTouch(1, new Vector2(160f, 200f), screen: screen);
            yield return null;

            Vector2 start = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);
            BeginTouch(2, start, screen: screen);
            yield return null;
            sticks.Tick();
            foreach (ETouch t in ETouch.activeTouches)
            {
                Debug.Log($"[probe] tick1 sees id={t.touchId} phase={t.phase} at={t.screenPosition}");
            }
            Debug.Log($"[probe] tick1 move={sticks.Move} look={sticks.LookPixels}");

            MoveTouch(2, start + new Vector2(0f, 400f), screen: screen);
            yield return null;
            sticks.Tick();
            foreach (ETouch t in ETouch.activeTouches)
            {
                Debug.Log($"[probe] tick2 sees id={t.touchId} phase={t.phase} at={t.screenPosition}");
            }
            Debug.Log($"[probe] tick2 move={sticks.Move} look={sticks.LookPixels}");

            EnhancedTouchSupport.Disable();
        }
    }
}
