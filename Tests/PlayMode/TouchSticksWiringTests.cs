using System.Collections;
using NUnit.Framework;
using UnityEngine.TestTools;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UIElements;
using ArcadeControls;

namespace ArcadeControls.Tests
{
    /// <summary>
    /// A real finger, injected — does a touch actually reach the sticks?
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gap this closes, and it is the gap that mattered.</b>
    /// <see cref="TouchResponseTests"/> proves the arithmetic and can prove nothing
    /// about the wiring: whether Enhanced Touch is on, whether the phases are read
    /// the right way round, whether a finger that lands on the left half becomes
    /// movement and one on the right becomes a turn. All of that sat unverified
    /// behind "you need a touchscreen", and the attempts to get one were a dead end
    /// — the iOS Simulator drops synthesised clicks (macOS withholds that from a
    /// process without Accessibility permission, while still allowing the mouse to
    /// MOVE, so the tooling looks like it is working and is not), and a batchmode
    /// Editor has no fingers at all.
    /// </para>
    /// <para>
    /// <b>The input system will make one.</b> <c>InputTestFixture</c> adds a virtual
    /// <c>Touchscreen</c> and queues events onto it, which is a real device as far as
    /// everything downstream is concerned. So the question "does a touch move the
    /// player" gets a cheap, repeatable answer that needs no phone, no Simulator and
    /// no permission — and it is the question that four hours of screenshots could
    /// not settle.
    /// </para>
    /// <para>
    /// <b>PlayMode, and that is not a preference.</b> These were written as EditMode
    /// tests first and every one of them read zero. <c>EnhancedTouch</c> keeps
    /// <c>activeTouches</c> per FRAME — it is rebuilt from the device on each input
    /// update and a touch is only 'active' for the frame it arrived in — and an
    /// EditMode test never advances a frame, so the queue was processed into a list
    /// that was rebuilt empty before anything read it. The failure looked exactly
    /// like a dead control path, which is the trap worth writing down: a harness
    /// that cannot deliver the input reports the same thing as a game that ignores
    /// it.
    /// </para>
    /// <para>
    /// Coordinates are screen pixels with the origin bottom-left, which is what a
    /// real touch carries.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TouchSticksWiringTests : InputTestFixture
    {
        private Touchscreen _screen;
        private VisualElement _root;

        public override void Setup()
        {
            base.Setup();
            _screen = InputSystem.AddDevice<Touchscreen>();
            EnhancedTouchSupport.Enable();

            //[[ A root with a real size, because ToPanel divides by it and a zero
            //   bound is the "not laid out yet" case rather than the one under test.
            //   Panel points are made equal to screen pixels here so a coordinate in
            //   is a coordinate out; the scaling itself is TouchResponse's to prove. ]]
            _root = new VisualElement();
            _root.style.width = Screen.width;
            _root.style.height = Screen.height;
        }

        public override void TearDown()
        {
            EnhancedTouchSupport.Disable();
            base.TearDown();
        }

        private TouchSticks Make(TouchSticks.LookStyle look = TouchSticks.LookStyle.Drag)
        {
            return new TouchSticks(_root, null, 0.12f, look);
        }

        /// <summary>Puts a finger down and lets the sticks read it.</summary>
        private IEnumerator Down(TouchSticks sticks, Vector2 at, int id = 1)
        {
            BeginTouch(id, at, screen: _screen);
            yield return null;
            sticks.Tick();
        }

        private IEnumerator MoveTo(TouchSticks sticks, Vector2 at, int id = 1)
        {
            MoveTouch(id, at, screen: _screen);
            yield return null;
            sticks.Tick();
        }

        private IEnumerator Up(TouchSticks sticks, Vector2 at, int id = 1)
        {
            EndTouch(id, at, screen: _screen);
            yield return null;
            sticks.Tick();
        }

        // ── The walk stick ────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator AFingerOnTheLeftHalfWalks()
        {
            var sticks = Make();
            var origin = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);

            yield return Down(sticks, origin);
            Assert.AreEqual(Vector2.zero, sticks.Move, "a finger that has not moved is not a push");

            //[[ Pushed 'up' the screen, which is forward. Far enough to clear the
            //   dead zone by a wide margin whatever the DPI of the test machine. ]]
            yield return MoveTo(sticks, origin + new Vector2(0f, 400f));

            Assert.Greater(sticks.Move.y, 0.1f, "pushing up the screen must walk forward");
            Assert.AreEqual(0f, sticks.Move.x, 0.05f, "a straight push must not strafe");
        }

        [UnityTest]
        public IEnumerator LiftingTheFingerStopsTheWalkDead()
        {
            var sticks = Make();
            var origin = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);

            yield return Down(sticks, origin);
            yield return MoveTo(sticks, origin + new Vector2(0f, 400f));
            Assert.Greater(sticks.Move.magnitude, 0.1f);

            yield return Up(sticks, origin + new Vector2(0f, 400f));
            Assert.AreEqual(Vector2.zero, sticks.Move,
                            "a lifted finger must stop the walk — a stick that keeps its "
                          + "last push is a player still walking after they let go");
            Assert.IsFalse(sticks.Sprint);
        }

        [UnityTest]
        public IEnumerator PushingSidewaysStrafes()
        {
            var sticks = Make();
            var origin = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);
            yield return Down(sticks, origin);
            yield return MoveTo(sticks, origin + new Vector2(400f, 0f));

            Assert.Greater(sticks.Move.x, 0.1f, "pushing right must strafe right");
            Assert.AreEqual(0f, sticks.Move.y, 0.05f);
        }

        // ── Look: drag ────────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator AFingerOnTheRightHalfTurnsTheView()
        {
            var sticks = Make(TouchSticks.LookStyle.Drag);
            var origin = new Vector2(Screen.width * 0.8f, Screen.height * 0.5f);

            yield return Down(sticks, origin);
            yield return MoveTo(sticks, origin + new Vector2(300f, 0f));

            Assert.Greater(sticks.LookPixels.x, 0f, "a drag right must turn the view right");
            Assert.AreEqual(Vector2.zero, sticks.Move, "and must not also walk");
        }

        [UnityTest]
        public IEnumerator ADragIsSpentOnceAndDoesNotCreepAfterwards()
        {
            //[[ The look delta is a DISPLACEMENT, so it must be reported for the
            //   frame it happened in and then forgotten. A version that kept its last
            //   value would turn the view for as long as nothing else touched the
            //   screen -- which reads as the game spinning on its own. ]]
            var sticks = Make(TouchSticks.LookStyle.Drag);
            var origin = new Vector2(Screen.width * 0.8f, Screen.height * 0.5f);

            yield return Down(sticks, origin);
            yield return MoveTo(sticks, origin + new Vector2(300f, 0f));
            Assert.Greater(sticks.LookPixels.x, 0f);

            //[[ A tick with no new movement at all. ]]
            InputSystem.Update();
            sticks.Tick();
            Assert.AreEqual(Vector2.zero, sticks.LookPixels,
                            "a look delta must not survive the frame it was made in");
        }

        [UnityTest]
        public IEnumerator ASlowDragStillTurns_TheDeadZoneIsSpentOnce()
        {
            //[[ THE DEFECT THIS GUARDS. Applying the dead zone per frame throws away
            //   a slow deliberate turn entirely: a finger moving a few dots a frame
            //   never clears it and the view simply refuses to move. Accumulating
            //   while small and releasing once is what makes a slow turn slow rather
            //   than absent. ]]
            var sticks = Make(TouchSticks.LookStyle.Drag);
            var origin = new Vector2(Screen.width * 0.8f, Screen.height * 0.5f);
            yield return Down(sticks, origin);

            float total = 0f;
            Vector2 at = origin;
            for (int i = 0; i < 40; i++)
            {
                at += new Vector2(4f, 0f);          // four dots a frame: a crawl
                yield return MoveTo(sticks, at);
                total += sticks.LookPixels.x;
            }
            Assert.Greater(total, 0f, "a slow drag must eventually turn the view, not be eaten");
        }

        // ── Look: stick ───────────────────────────────────────────────────────

        [UnityTest]
        public IEnumerator InStickModeTheRightHalfDeflectsInsteadOfDragging()
        {
            var sticks = Make(TouchSticks.LookStyle.Stick);
            var origin = new Vector2(Screen.width * 0.8f, Screen.height * 0.5f);

            yield return Down(sticks, origin);
            yield return MoveTo(sticks, origin + new Vector2(400f, 0f));

            Assert.Greater(sticks.LookStick.x, 0.1f, "a look STICK reports a deflection");
            Assert.AreEqual(Vector2.zero, sticks.LookPixels,
                            "and must not also report a drag — a host reads one or the other");

            yield return Up(sticks, origin + new Vector2(400f, 0f));
            Assert.AreEqual(Vector2.zero, sticks.LookStick, "and it centres when released");
        }

        // ── The two halves are independent ────────────────────────────────────

        [UnityTest]
        public IEnumerator WalkingAndLookingAtOnceDoNotStealEachOther()
        {
            var sticks = Make(TouchSticks.LookStyle.Drag);
            var left = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);
            var right = new Vector2(Screen.width * 0.8f, Screen.height * 0.5f);

            yield return Down(sticks, left, id: 1);
            yield return MoveTo(sticks, left + new Vector2(0f, 400f), id: 1);

            yield return Down(sticks, right, id: 2);
            yield return MoveTo(sticks, right + new Vector2(300f, 0f), id: 2);

            Assert.Greater(sticks.Move.y, 0.1f, "the walk must survive a second finger");
            Assert.Greater(sticks.LookPixels.x, 0f, "and the turn must happen alongside it");
        }

        [UnityTest]
        public IEnumerator ReleaseDropsEveryFinger()
        {
            //[[ What a pause does. A stick left mid-push while a menu opens would
            //   resume a walk the player let go of. ]]
            var sticks = Make();
            var left = new Vector2(Screen.width * 0.2f, Screen.height * 0.4f);
            yield return Down(sticks, left);
            yield return MoveTo(sticks, left + new Vector2(400f, 0f));
            Assert.Greater(sticks.Move.magnitude, 0.1f);

            sticks.Release();
            Assert.AreEqual(Vector2.zero, sticks.Move);
            Assert.AreEqual(Vector2.zero, sticks.LookPixels);
        }

        [UnityTest]
        public IEnumerator TheHudBandRefusesFingersThatBelongToTheHud()
        {
            //[[ A tap on MAP or PAUSE must not also start a look drag. Maze found
            //   this; the band is the module's now. ]]
            var sticks = Make(TouchSticks.LookStyle.Drag);
            sticks.HudBandTop = 0.15f;

            var inBand = new Vector2(Screen.width * 0.8f, Screen.height * 0.95f);
            yield return Down(sticks, inBand);
            yield return MoveTo(sticks, inBand + new Vector2(300f, 0f));

            Assert.AreEqual(Vector2.zero, sticks.LookPixels,
                            "a finger that lands in the HUD band must not turn the view");
        }
    }
}
