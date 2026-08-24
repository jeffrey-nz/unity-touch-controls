using NUnit.Framework;
using UnityEngine;
using ArcadeControls;

namespace ArcadeControls.Tests
{
    /// <summary>
    /// The control feel, asserted without a device.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Every one of these was shipped to a phone unverified before it was
    /// written.</b> The module reaches its own arithmetic only through real touches,
    /// and a touchscreen is what a test does not have — the Simulator refuses
    /// synthesised taps and a batchmode Editor has no fingers — so "does the stick
    /// respond correctly" was being answered by photographing a screen, which cannot
    /// answer it.
    /// </para>
    /// <para>
    /// <b>Two of these guard defects that really happened</b>, which is the only kind
    /// of assertion worth having: the unit mix-up that drew the sticks at twice their
    /// size, and the look dead zone that ate slow turns entirely. Both are named at
    /// the test that covers them.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class TouchResponseTests
    {
        const float Reach = 170f;   // ~1.35 cm at 326 ppi
        const float Dead = 20f;

        // ── The dead zone, and what happens just past it ──────────────────────

        [Test]
        public void InsideTheDeadZoneIsNoPushAtAll()
        {
            Assert.AreEqual(0f, TouchResponse.Deflection(0f, Reach, Dead));
            Assert.AreEqual(0f, TouchResponse.Deflection(Dead - 0.01f, Reach, Dead));
        }

        [Test]
        public void JustPastTheDeadZoneIsACrawl_NotAJumpToAQuarterSpeed()
        {
            //[[ The point of remapping FROM the dead zone. Measured from zero, a
            //   push one dot past a 20-dot dead zone would already be 12% of full
            //   travel, and with the walk curve on top the player's first
            //   perceptible movement would be a lurch. ]]
            float justPast = TouchResponse.Walk(TouchResponse.Deflection(Dead + 1f, Reach, Dead));
            Assert.Less(justPast, 0.02f, "the first millimetre past the dead zone must be a crawl");
            Assert.Greater(justPast, 0f, "and it must not be nothing");
        }

        [Test]
        public void FullReachIsFullSpeed_AndBeyondItStaysFullSpeed()
        {
            Assert.AreEqual(1f, TouchResponse.Deflection(Reach, Reach, Dead), 1e-5f);
            //[[ A thumb that slides off the ring keeps walking rather than stopping
            //   dead, which is the single most alarming thing a stick can do. ]]
            Assert.AreEqual(1f, TouchResponse.Deflection(Reach * 3f, Reach, Dead), 1e-5f);
            Assert.AreEqual(1f, TouchResponse.Walk(1f), 1e-5f);
        }

        [Test]
        public void TheWalkCurveIsGentleLowDown_AndNeverOvershoots()
        {
            //[[ Slower than linear everywhere in between -- that IS the precision --
            //   and pinned at both ends so full push is exactly full speed. ]]
            for (float d = 0.05f; d < 1f; d += 0.05f)
            {
                Assert.Less(TouchResponse.Walk(d), d + 1e-5f,
                            $"the walk curve must not exceed linear at {d:0.00}");
            }
            Assert.AreEqual(0f, TouchResponse.Walk(0f), 1e-5f);
        }

        [Test]
        public void ADegenerateRingDoesNotDivideByZero()
        {
            //[[ reach == dead is a screen that reported a nonsense DPI. It must
            //   produce a usable number rather than a NaN that propagates into a
            //   transform and puts the player at the origin. ]]
            float d = TouchResponse.Deflection(50f, 10f, 10f);
            Assert.IsFalse(float.IsNaN(d));
            Assert.That(d, Is.InRange(0f, 1f));
        }

        // ── Sprint hysteresis ─────────────────────────────────────────────────

        [Test]
        public void SprintEngagesHigh_ReleasesLow_AndHoldsInBetween()
        {
            const float on = 0.88f, off = 0.72f;

            Assert.IsFalse(TouchResponse.Sprinting(false, 0.80f, on, off),
                           "0.80 must not START a sprint");
            Assert.IsTrue(TouchResponse.Sprinting(true, 0.80f, on, off),
                          "but 0.80 must not END one either — that is the hysteresis");

            Assert.IsTrue(TouchResponse.Sprinting(false, 0.90f, on, off));
            Assert.IsFalse(TouchResponse.Sprinting(true, 0.60f, on, off));
        }

        [Test]
        public void AThumbWanderingAtTheEdgeDoesNotFlicker()
        {
            //[[ The defect in one line: a single threshold at 0.85 turns a 3% wander
            //   into several transitions a second. Walk the wander and count. ]]
            const float on = 0.88f, off = 0.72f;
            float[] wander = { 0.86f, 0.83f, 0.87f, 0.84f, 0.86f, 0.85f };

            bool sprint = false;
            int changes = 0;
            foreach (float w in wander)
            {
                bool next = TouchResponse.Sprinting(sprint, w, on, off);
                if (next != sprint) changes++;
                sprint = next;
            }
            Assert.AreEqual(0, changes, "a wander wholly between the two thresholds must not change state");
        }

        // ── Units: the two bugs that actually shipped ─────────────────────────

        [Test]
        public void LookGainUndoesTheDpiDifference_NotJustTheSensitivity()
        {
            //[[ THE BUG THIS IS NAMED AFTER. Raw finger pixels handed to a mouse's
            //   degrees-per-pixel turn at the wrong rate by the ratio of the two
            //   devices' resolutions. Assert the OUTCOME -- degrees per centimetre --
            //   rather than the factor, because the factor is the thing that was
            //   wrong. ]]
            const float hostDegPerPx = 0.12f;   // the walker's mouse sensitivity
            const float wantDegPerCm = 32f;

            foreach (float dpi in new[] { 96f, 264f, 326f, 460f })
            {
                float dots = TouchResponse.DotsPerCm(dpi);
                float gain = TouchResponse.LookGain(hostDegPerPx, wantDegPerCm, dots);

                // one centimetre of thumb, through the gain, through the host
                float degrees = dots * gain * hostDegPerPx;
                Assert.AreEqual(wantDegPerCm, degrees, 0.01f,
                                $"a centimetre must turn {wantDegPerCm} degrees at {dpi} dpi");
            }
        }

        [Test]
        public void AMissingDpiFallsBackRatherThanExploding()
        {
            Assert.AreEqual(TouchResponse.DotsPerCm(160f), TouchResponse.DotsPerCm(0f), 1e-4f);
            Assert.Greater(TouchResponse.DotsPerCm(-5f), 0f);
        }

        [Test]
        public void ScreenPixelsConvertToPanelPoints_IncludingTheYFlip()
        {
            //[[ THE OTHER BUG THAT SHIPPED. A panel scaled to make a desktop HUD
            //   legible in a hand is half the screen's size in points, and a size
            //   computed in screen pixels then applied as points comes out twice too
            //   big. Here: a 1792x828 screen on an 896x414 panel is exactly 0.5. ]]
            var panel = new Rect(0f, 0f, 896f, 414f);

            Vector2 topLeft = TouchResponse.ToPanel(new Vector2(0f, 828f), panel, 1792, 828);
            Assert.AreEqual(0f, topLeft.x, 1e-3f);
            Assert.AreEqual(0f, topLeft.y, 1e-3f, "screen TOP maps to panel y=0");

            Vector2 bottomLeft = TouchResponse.ToPanel(new Vector2(0f, 0f), panel, 1792, 828);
            Assert.AreEqual(414f, bottomLeft.y, 1e-3f, "screen BOTTOM maps to panel height");

            Vector2 middle = TouchResponse.ToPanel(new Vector2(896f, 414f), panel, 1792, 828);
            Assert.AreEqual(448f, middle.x, 1e-3f);
            Assert.AreEqual(207f, middle.y, 1e-3f);
        }

        [Test]
        public void AnUnlaidPanelPassesTheCoordinateThroughUnchanged()
        {
            //[[ worldBound is zero until the first layout, and the callback runs
            //   again with the real number. Returning the input is the honest
            //   no-op; scaling by zero would put every control at the origin. ]]
            Vector2 p = TouchResponse.ToPanel(new Vector2(100f, 200f), new Rect(0, 0, 0, 0), 1792, 828);
            Assert.AreEqual(new Vector2(100f, 200f), p);
        }

        // ── Phone vs tablet ───────────────────────────────────────────────────

        [Test]
        public void ThePhoneTabletSplitLandsOnTheRightSideOfRealDevices()
        {
            // iPhone 11: 828x1792 at 326 ppi ≈ 6.06"
            Assert.Less(TouchResponse.Diagonal(828, 1792, 326f), 6.5f, "iPhone 11 is a phone");
            // iPad Pro 12.9": 2048x2732 at 264 ppi ≈ 12.9"
            Assert.Greater(TouchResponse.Diagonal(2048, 2732, 264f), 6.5f, "iPad Pro is a tablet");
            // iPhone 17 Pro Max-ish: 1320x2868 at 460 ppi ≈ 6.86" — still a phone in the hand,
            // and the reason this boundary is stated in inches rather than in pixels.
            Assert.AreEqual(6.86f, TouchResponse.Diagonal(1320, 2868, 460f), 0.05f);
        }
    }
}
