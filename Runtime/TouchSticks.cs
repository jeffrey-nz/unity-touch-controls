using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UIElements;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using ETouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace ArcadeControls
{
    /// <summary>
    /// First-person controls for a host with no keyboard: a floating stick to walk
    /// with, a drag to look with, and a row of buttons.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It knows nothing about any game.</b> No scene, no player, no camera — it
    /// reads fingers and publishes <see cref="Move"/>, <see cref="LookPixels"/> and
    /// <see cref="Sprint"/>, and the host decides what those mean. That is what lets
    /// one copy serve a starship and a hedge maze, and it is the reason the buttons
    /// arrive as an <see cref="Button"/> list rather than being named here.
    /// </para>
    /// <para>
    /// <b>Everything a thumb touches is measured in CENTIMETRES, not pixels.</b>
    /// This is the whole difference between controls that transfer between devices
    /// and controls that have to be re-tuned for each one. A stick sized as a
    /// fraction of the screen is a different stick on a phone and a tablet even
    /// though the thumb is the same thumb; a look sensitivity in degrees-per-pixel
    /// turns four times faster on a 326 ppi phone than on a 96 ppi monitor for the
    /// same movement of the hand. Both were true of the first version of this and
    /// both are why it felt wrong.
    /// </para>
    /// <para>
    /// <b>Drag to look, stick to walk — deliberately not two sticks.</b> A look
    /// stick turns at a rate and has to be tuned against the frame; a drag is a
    /// displacement, which is what a mouse delta is, so a host can put it through
    /// whatever clamp it already applies to the mouse and inherit that reasoning.
    /// </para>
    /// </remarks>
    public sealed class TouchSticks
    {
        // ── What the host reads ───────────────────────────────────────────────

        /// <summary>Where the walk stick is pushed: x = strafe, y = forward, -1..1.</summary>
        public Vector2 Move { get; private set; }

        /// <summary>
        /// This frame's look drag, already scaled to the host's own units by
        /// <see cref="LookGain"/> — feed it wherever a mouse delta goes.
        /// </summary>
        public Vector2 LookPixels { get; private set; }

        /// <summary>Is the stick pushed far enough over to be a run?</summary>
        public bool Sprint { get; private set; }

        /// <summary>
        /// How far the LOOK stick is pushed, -1..1 — for hosts that turn at a rate
        /// rather than by a displacement. Always zero in <see cref="LookStyle.Drag"/>.
        /// </summary>
        /// <remarks>
        /// Multiply by your degrees-per-second and by <c>Time.deltaTime</c>.
        /// </remarks>
        public Vector2 LookStick { get; private set; }

        /// <summary>How the right hand turns the view.</summary>
        /// <remarks>
        /// <para>
        /// <b>Two schemes, because two shipped games disagree and both are right.</b>
        /// A drag is a displacement and can reuse a mouse pipeline whole, which is
        /// what a game with no touch history should start from. A stick turns at a
        /// rate, holds a turn without the thumb travelling, and is what a player who
        /// already owns the game has in their hands.
        /// </para>
        /// <para>
        /// <b>This exists so that sharing this module is not a gameplay change.</b>
        /// Maze is on the App Store with a look stick; taking that away to make one
        /// code path would be shipping a different game to people who bought this
        /// one. The physical sizing, the dead zones and the sprint hysteresis are
        /// the improvements worth spreading, and none of them is a scheme.
        /// </para>
        /// </remarks>
        public enum LookStyle
        {
            /// <summary>Swipe to turn. Publishes <see cref="LookPixels"/>.</summary>
            Drag = 0,

            /// <summary>A second floating stick. Publishes <see cref="LookStick"/>.</summary>
            Stick = 1,
        }

        /// <summary>Is there a touchscreen to control this with?</summary>
        /// <remarks>
        /// <para>
        /// <b>The device first, because it is the true answer</b> — a desktop with a
        /// touch monitor has fingers and no mobile platform define, and a phone
        /// simulator is a desktop process that genuinely reports a touchscreen.
        /// </para>
        /// <para>
        /// <b>And the platform as a backstop, because the device can be LATE.</b>
        /// Hosts ask this once, while building their HUD, and a <c>Touchscreen</c> is
        /// registered by the input backend rather than existing from the first frame.
        /// Losing that race on a phone does not degrade — it builds no controls at
        /// all, for the whole session, on the one host that has nothing else.
        /// </para>
        /// </remarks>
        public static bool Present
        {
            get { return Touchscreen.current != null || Application.isMobilePlatform; }
        }

        // ── The physical constants, which are the feel ────────────────────────

        /// <summary>Dots per centimetre on this screen.</summary>
        /// <remarks>
        /// A device that declines to report its DPI is assumed to be a 160 dpi phone,
        /// which is the low end — guessing low makes controls slightly large rather
        /// than unusably small, and only one of those can be recovered from by a
        /// player.
        /// </remarks>
        public static float DotsPerCm
        {
            get { return TouchResponse.DotsPerCm(Screen.dpi); }
        }

        /// <summary>Screen diagonal in inches, for telling a phone from a tablet.</summary>
        public static float DiagonalInches
        {
            get { return TouchResponse.Diagonal(Screen.width, Screen.height, Screen.dpi); }
        }

        /// <summary>Is this a tablet rather than a phone?</summary>
        public static bool Tablet
        {
            get { return DiagonalInches >= 6.5f; }
        }

        //[[ HOW FAR THE THUMB TRAVELS FOR FULL SPEED, and 1.35 cm is a measurement
        //   rather than a preference: it is about the reach of a thumb pivoting at
        //   its own knuckle without the hand moving on the device, which is the
        //   gesture a stick has to live inside. The first version used a sixth of
        //   the short screen edge, which is 1.08 cm on an iPhone 11 and 2.6 cm on a
        //   12.9" iPad -- one twitchy, the other unreachable, from one line of code
        //   that looks resolution-independent and is not. ]]
        private const float StickReachCm = 1.15f;

        //[[ Under this, a finger is holding still rather than pushing. Small: the
        //   stick FLOATS to where the thumb lands, so its centre is already where
        //   the player meant, and a large dead zone there costs precision without
        //   buying anything. ]]
        private const float StickDeadCm = 0.16f;

        //[[ How far the view turns for a centimetre of drag. 32 deg/cm puts a half
        //   turn in a 5.6 cm swipe -- about a third of the long edge of a phone,
        //   which is one comfortable thumb sweep.
        //
        //   THE FIRST VERSION HAD NO SUCH NUMBER and simply handed raw pixels to the
        //   host's mouse sensitivity. On a 326 ppi screen that is 128 dots per
        //   centimetre against a mouse's 38, so the ship turned at roughly a third
        //   of the intended rate and the only cure available to a player was to keep
        //   swiping. Sensitivity belongs in units of the hand. ]]
        private const float LookDegreesPerCm = 32f;

        //[[ A tap is not a drag. Below this the finger has not moved enough to mean
        //   a turn, and without it every button press and every attempt to start the
        //   stick nudges the view a degree or two -- which reads as drift, and drift
        //   in a first-person view reads as the game being broken. ]]
        private const float LookDeadCm = 0.12f;

        //[[ HOW VISIBLE A RESTING RING IS, and 0.30 was too little to find.
        //
        //   The first frame ever captured of these controls has the walk ring over a
        //   lit corridor wall, and it is very nearly invisible -- a player who does
        //   not already know there is a stick there has no way to learn it. That is
        //   the one thing a control cannot afford to be, and it is invisible for the
        //   ordinary reason: the ring is white at low alpha and so is the wall.
        //
        //   Raised, and given a dark fill rather than a near-transparent one, so it
        //   reads as a shape against a light background as well as a dark one. Still
        //   well under the active value, because a control a thumb is not touching
        //   should recede -- the frame is the game, not the HUD. ]]
        private const float RestOpacity = 0.55f;
        private const float ActiveOpacity = 0.9f;

        //[[ Sprint engages high and releases lower, because a thumb held at the edge
        //   of a stick wanders by a few percent and a single threshold makes that
        //   wander audible: the pace flickers between walk and run several times a
        //   second while the player is doing nothing at all. ]]
        private const float SprintOn = 0.88f;
        private const float SprintOff = 0.72f;

        /// <summary>
        /// Makes an authored-for-desktop panel legible in a hand.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The HUD was authored in pixels for a 1200×800 window</b>, and
        /// <c>ShipHudPanel</c> is <c>ConstantPixelSize</c>, which means one UI pixel
        /// is one SCREEN pixel wherever it lands. On the desktop those agree. On an
        /// iPhone 11 the screen is 1792×828 physical pixels at 326 ppi, so the
        /// HUD's 9 px labels render nine dots tall — about 0.7 mm, which is not
        /// small text, it is a grey line.
        /// </para>
        /// <para>
        /// <b>ScaleWithScreenSize, and a reference resolution well under the
        /// authored one.</b> Scaling alone only preserves the desktop's proportions,
        /// and the desktop's proportions are what is wrong: a 9 px caption is fine
        /// on a monitor an arm away in a 1200 px window and is not fine occupying
        /// 0.5% of a phone held at reading distance. Quoting a SMALLER screen than
        /// the art assumes is what makes everything bigger, in one number, without
        /// touching a stylesheet or re-authoring a layout.
        /// </para>
        /// <para>
        /// <b>Not ConstantPhysicalSize</b>, which is the mode this obviously wants
        /// and is a trap here: it scales by DPI and ignores the reference
        /// resolution, so at 326 ppi the layout would be asked for 3.4× its authored
        /// size — some 4,000 logical pixels wide on a screen that has 1,792. A
        /// fixed-reference layout overflows rather than enlarges.
        /// </para>
        /// </remarks>
        public static void FitPanel(PanelSettings panel)
        {
            if (panel == null)
            {
                return;
            }
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            //[[ Halfway, because the ship's HUD hangs things off all four edges --
            //   the readout top-left, the compass across the top, the minimap
            //   bottom-right. Matching width alone lets a tall screen crop the
            //   bottom row; matching height alone lets a wide one crop the compass. ]]
            panel.match = 0.5f;
            //[[ THE AUTHORED SIZE, NOT A SMALLER ONE -- and the smaller one is a
            //   mistake worth keeping the note for.
            //
            //   This quoted 760x430 against art authored for 1200x800, on the
            //   reasoning that scaling alone preserves the desktop's proportions and
            //   the desktop's proportions are what is wrong. The first half is true
            //   and the conclusion does not follow: it makes EVERYTHING 1.6x its
            //   designed share of the screen, and most of this HUD was never too
            //   small. The minimap is authored at 22% of the panel's height and came
            //   out at 45% -- half the screen, for a dial. The verdict was "too big
            //   and clunky" and it was right.
            //
            //   What was actually too small is TEXT, and only the smallest of it:
            //   nineteen classes at 8-10px against a top end of 30. A single scale
            //   cannot fix one without inflating the other, so it does not try. The
            //   panel now reproduces the authored layout and `ShipHud.uss` raises
            //   those nineteen under `.touch`, which is the only place that knows
            //   which text is a caption and which is a title.
            //
            //   A tablet quotes larger still, so a 13-inch screen is not asked to
            //   give a phone's share of itself to the HUD. ]]
            panel.referenceResolution = Tablet
                ? new Vector2Int(1400, 933)
                : new Vector2Int(1200, 800);
            Debug.Log($"[TouchSticks] panel fitted: {(Tablet ? "tablet" : "phone")}, "
                    + $"{DiagonalInches:0.0}\" at {Screen.dpi:0} dpi, "
                    + $"reference {panel.referenceResolution.x}×{panel.referenceResolution.y}.");
        }

        /// <summary>
        /// What to multiply a raw finger drag by, given the host's own
        /// degrees-per-pixel, so that the view turns <see cref="LookDegreesPerCm"/>
        /// per centimetre of thumb.
        /// </summary>
        /// <remarks>
        /// Handed the host's sensitivity rather than replacing it, so a host keeps
        /// whatever clamping and smoothing it already applies to a mouse and this
        /// only fixes the units. A host with no such number passes 1.
        /// </remarks>
        public static float LookGain(float hostDegreesPerPixel)
        {
            return TouchResponse.LookGain(hostDegreesPerPixel, LookDegreesPerCm, DotsPerCm);
        }

        private float Reach { get { return StickReachCm * DotsPerCm; } }
        private float Dead { get { return StickDeadCm * DotsPerCm; } }

        /// <summary>
        /// How far in from each screen edge the controls must stay, in panel points.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>A ring at a fixed inset lands under the home indicator.</b> An iPhone's
        /// usable rectangle is not its screen: a notch takes a bite out of the top
        /// and the home indicator owns a strip along the bottom, which is exactly
        /// where a thumb stick rests. A control there is not merely close to the
        /// edge — the system swallows the gesture, so the stick intermittently does
        /// nothing and the player cannot tell why.
        /// </para>
        /// <para>
        /// Borrowed from maze, which had it right before this module existed and is
        /// the reason to read a shipped implementation before replacing it.
        /// </para>
        /// </remarks>
        private Vector4 SafeInset
        {
            get
            {
                Rect sa = Screen.safeArea;
                if (sa.width < 1f || sa.height < 1f)
                {
                    return Vector4.zero;
                }
                float s = PanelScale;
                return new Vector4(
                    sa.xMin * s,                          // left
                    (Screen.width - sa.xMax) * s,         // right
                    sa.yMin * s,                          // bottom
                    (Screen.height - sa.yMax) * s);       // top
            }
        }

        // ── State ─────────────────────────────────────────────────────────────

        private readonly VisualElement _root;
        private readonly float _lookGain;
        private VisualElement _stickBase;
        private VisualElement _stickKnob;
        private VisualElement _buttonRow;
        private readonly List<UnityEngine.UIElements.Button> _buttons =
            new List<UnityEngine.UIElements.Button>();

        private readonly LookStyle _lookStyle;
        private VisualElement _lookBase;
        private VisualElement _lookKnob;

        private int _moveFinger = -1;
        private int _lookFinger = -1;
        private Vector2 _moveOrigin;
        private Vector2 _lookOrigin;
        private Vector2 _lookLast;
        private Vector2 _lookCarry;
        private bool _lookMoved;

        /// <summary>One on-screen button: what it says, and what it does.</summary>
        public struct Button
        {
            public string Label;
            public Action Do;
        }

        /// <param name="panelRoot">The UI Toolkit root the controls are added to.</param>
        /// <param name="buttons">Rows to show, in order. Ones with no action are skipped.</param>
        /// <param name="hostDegreesPerPixel">
        /// What the host turns the view by, per pixel of mouse movement — used only
        /// to put <see cref="LookPixels"/> into the host's own units. Pass 1 if the
        /// host has no such number.
        /// </param>
        public TouchSticks(VisualElement panelRoot, IList<Button> buttons,
                           float hostDegreesPerPixel)
            : this(panelRoot, buttons, hostDegreesPerPixel, LookStyle.Drag)
        {
        }

        /// <summary>
        /// Use art the host has already authored, instead of the plain rings this
        /// draws for itself.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>A shared control must not impose a look.</b> One of the two games here
        /// arrived with its joystick already in UXML, styled in its own stylesheet
        /// to match a medieval HUD; the other had nothing and wants a ring. A module
        /// that can only draw its own would force the first to choose between its
        /// appearance and these improvements, which is not a choice worth offering.
        /// </para>
        /// <para>
        /// Call before the first <see cref="Tick"/>. Any element passed as null is
        /// drawn by this class as usual, so a host can adopt the move stick and let
        /// the look ring be generated, or the other way about.
        /// </para>
        /// </remarks>
        public void Adopt(VisualElement moveBase, VisualElement moveKnob,
                          VisualElement lookBase, VisualElement lookKnob)
        {
            Swap(ref _stickBase, moveBase);
            Swap(ref _stickKnob, moveKnob);
            Swap(ref _lookBase, lookBase);
            Swap(ref _lookKnob, lookKnob);
            _adopted = true;
            //[[ The host's own stylesheet owns every size from here. Re-running the
            //   physical sizing over adopted art would overwrite exactly what the
            //   host adopted it to keep, so ApplySizes reads this and does the
            //   placement only. ]]
            ApplySizes();
        }

        private static void Swap(ref VisualElement mine, VisualElement theirs)
        {
            if (theirs == null)
            {
                return;
            }
            if (mine != null && mine.parent != null)
            {
                mine.RemoveFromHierarchy();
            }
            mine = theirs;
            mine.pickingMode = PickingMode.Ignore;
        }

        private bool _adopted;

        /// <summary>
        /// A band across the top of the screen, as a fraction of its height, where a
        /// touch belongs to the HUD rather than to these controls.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>A tap on a HUD button must not also start a look drag.</b> UI Toolkit
        /// gives the button its click and this class sees the same finger go down,
        /// so without a guard the view lurches by the width of the tap every time
        /// somebody opens the map. Maze found this and fixed it with a 15% band
        /// before this module existed.
        /// </para>
        /// <para>
        /// A fraction rather than a rectangle, because the host's HUD is laid out in
        /// its own units and asking it for a rectangle every frame is a coupling
        /// this class exists to avoid. Zero disables the band, which is right for a
        /// HUD with nothing tappable along the top.
        /// </para>
        /// </remarks>
        public float HudBandTop { get; set; }

        /// <summary>How much of the BOTTOM of the screen the host's own HUD owns.</summary>
        /// <remarks>
        /// <para>
        /// The mirror of <see cref="HudBandTop"/>, and it exists for a control that is
        /// HELD rather than tapped. A host's tap can survive also starting a look — the
        /// drag is over in a frame and the view barely moves. A thumb held on a throttle
        /// lever for several seconds drives the look stick underneath it the whole time,
        /// so the player steers and the camera swings and neither is what they asked
        /// for.
        /// </para>
        /// <para>
        /// Zero by default, so a host that never sets it behaves exactly as it did.
        /// Set it only while the HUD in question is actually on screen: a band reserved
        /// permanently is a third of the display that stops looking for no visible
        /// reason.
        /// </para>
        /// </remarks>
        public float HudBandBottom { get; set; }

        /// <param name="look">Swipe to turn, or a second stick.</param>
        public TouchSticks(VisualElement panelRoot, IList<Button> buttons,
                           float hostDegreesPerPixel, LookStyle look)
        {
            _root = panelRoot;
            _lookStyle = look;
            _lookGain = LookGain(hostDegreesPerPixel);
            _notSeen = id => !_seen.Contains(id);
            //[[ Enabled here rather than assumed: `activeTouches` is empty and stays
            //   empty until Enhanced Touch is switched on, and nothing says so. ]]
            EnhancedTouchSupport.Enable();
            BuildVisuals(buttons);
            Debug.Log($"[TouchSticks] {(Tablet ? "tablet" : "phone")} "
                    + $"{DiagonalInches:0.0}\" at {Screen.dpi:0} dpi · "
                    + $"stick {Reach:0} px · look gain {_lookGain:0.00}");
        }

        /// <summary>Reads the fingers. Call once a frame, before movement.</summary>
        public void Tick()
        {
            //[[ Cleared every frame: a drag that ends between two calls would
            //   otherwise leave its last delta standing and the view would creep. ]]
            LookPixels = Vector2.zero;
            if (!EnhancedTouchSupport.enabled)
            {
                return;
            }

            //[[ A MOUSE STANDS IN FOR A FINGER WHEN THERE IS NO FINGER, and this is
            //   the difference between controls that can be tested and controls that
            //   can only be shipped.
            //
            //   Touch controls are invisible to every desktop workflow: Play mode, a
            //   headless capture, an automated walk. The whole of this class was
            //   written for zombie-escape's phone build and could not be exercised
            //   once before it was on a device, because the Simulator refuses
            //   synthesised taps and a batchmode Editor has no fingers. Maze had
            //   this from the start and it is the single most useful thing it had.
            //
            //   Ids well outside the range a real touch uses, so the two paths can
            //   share every branch below without a mode flag. ]]
            //[[ ...and it runs at the END of this method, not here. The version that
            //   ran here returned early, and that return is the worst defect this
            //   module has had -- see the note beside the call. ]]

            //[[ WHAT IS STILL DOWN, RECONCILED AFTER THE LOOP -- see the note at
            //   the end of this method. ]]
            _seen.Clear();

            foreach (ETouch t in ETouch.activeTouches)
            {
                int id = t.touchId;
                Vector2 at = t.screenPosition;

                //[[ IN PROGRESS IS THE QUESTION, NOT WHICH PHASE.
                //
                //   `activeTouches` still lists a finger in the frame it lifts, and
                //   the phase it carries there is not reliably `Ended` -- an injected
                //   touch reads `Stationary` after a move and after a release alike,
                //   so a switch on the phase drove the stick with a finger that was
                //   already off the glass and then never released it. Two rounds of
                //   this were spent reasoning about phases; `isInProgress` is the
                //   property that means what the code needs and it is one call. ]]
                if (!t.isInProgress)
                {
                    continue;
                }
                _seen.Add(id);
                switch (t.phase)
                {
                    case ETouchPhase.Began:
                    case ETouchPhase.Moved:
                    case ETouchPhase.Stationary:
                        //[[ A FINGER IS CLAIMED WHENEVER IT IS FIRST SEEN, NOT ONLY
                        //   IN THE FRAME IT BEGAN.
                        //
                        //   This case used to be `Began` alone, which reads as
                        //   obviously correct and is a live defect: `Began` lasts one
                        //   frame, so if `Tick` does not run in that exact frame the
                        //   touch is never claimed and the stick stays dead until the
                        //   player lifts and touches again. Everything downstream is
                        //   fine; the finger simply never enters.
                        //
                        //   NOT HYPOTHETICAL. A phone running this ship at 30 fps
                        //   while it streams a 25 MB scene drops frames exactly when
                        //   a player first reaches for the controls, and a walkabout
                        //   that begins during a hitch would have a dead stick with
                        //   no way to discover why. It was found by an injected touch
                        //   arriving as `Stationary` -- the test harness has the same
                        //   one-frame gap by construction, which is the luckiest
                        //   thing about it.
                        //
                        //   So: claim any in-progress touch this class does not
                        //   already hold. A floating stick centres wherever the thumb
                        //   is, so a late claim costs nothing -- the origin is simply
                        //   where the finger is now.
                        //
                        //   REJECTIONS ARE REMEMBERED, because they have to be. The
                        //   guard below refuses a finger that landed on a button or
                        //   in the HUD band; under `Began` that decision was made once
                        //   and the touch never considered again. Claiming on every
                        //   phase would re-offer the same finger a frame later, one
                        //   pixel outside the button, and the view would lurch on
                        //   every door after all. ]]
                        if (id != _moveFinger && id != _lookFinger)
                        {
                            Claim(id, at);
                        }

                        if (id == _moveFinger)
                        {
                            Push(at - _moveOrigin);
                        }
                        else if (id == _lookFinger)
                        {
                            if (_lookStyle == LookStyle.Stick)
                            {
                                PushLook(at - _lookOrigin);
                            }
                            else
                            {
                                Drag(at);
                            }
                        }
                        break;

                    case ETouchPhase.Ended:
                    case ETouchPhase.Canceled:
                        if (id == _moveFinger)
                        {
                            EndMove();
                        }
                        else if (id == _lookFinger)
                        {
                            EndLook();
                        }
                        //[[ And it stops being refused, so the id can be reused. ]]
                        _ignored.Remove(id);
                        break;
                }
            }

            //[[ A FINGER THAT IS NO LONGER THERE HAS LET GO, AND THAT IS NOT READ
            //   OFF AN EVENT.
            //
            //   The `Ended` case above is the tidy path and it cannot be the only
            //   one. `Ended` lasts a single frame exactly like `Began` did, so a
            //   `Tick` that misses it leaves the stick holding its last push -- and
            //   the last push is a direction the player is still walking in, with the
            //   thumb off the glass and no way to stop but to touch and lift again.
            //
            //   This is the same defect as the claim-only-on-Began one and strictly
            //   worse: failing to START moving is obvious and recoverable, and
            //   failing to STOP is neither. Both were invisible to every screenshot
            //   taken of this game and both were found by an injected touch in a
            //   test that takes a second to run.
            //
            //   So the claimed fingers are reconciled against what is actually down.
            //   An id that was not in `activeTouches` this frame is gone, whatever
            //   phase it left by, whether or not this method saw it go. ]]
            if (_moveFinger != -1 && _moveFinger != MouseMoveId
                && !_seen.Contains(_moveFinger))
            {
                EndMove();
            }
            if (_lookFinger != -1 && _lookFinger != MouseLookId
                && !_seen.Contains(_lookFinger))
            {
                EndLook();
            }
            _ignored.RemoveWhere(_notSeen);

            //[[ THE MOUSE COMES LAST, AND IT USED TO COME FIRST WITH A `return`.
            //
            //   That early return is the worst defect this module has had. When every
            //   finger lifts, `activeTouches` is EMPTY -- which is exactly the
            //   condition the mouse branch tested for -- so lifting your only finger
            //   skipped the reconcile above and left the stick holding its last push.
            //   A player who let go kept walking, with nothing on screen explaining
            //   why and no gesture that would stop it.
            //
            //   It survived a device build, a simulator session and four rounds of
            //   screenshots, because a photograph of a corridor cannot show that the
            //   player is still moving through it. `LiftingTheFingerStopsTheWalkDead`
            //   showed it in a second.
            //
            //   Ordered rather than branched: the fingers are read and reconciled
            //   first, and the mouse only stands in when nothing is under a finger.
            //   Its own ids are exempt from the reconcile above because they are not
            //   touches and can never appear in `activeTouches`. ]]
            if (ETouch.activeTouches.Count == 0)
            {
                Mouse();
            }
        }

        private const int MouseMoveId = 998;
        private const int MouseLookId = 999;

        /// <summary>Drives the same sticks from a held mouse button, for the desktop.</summary>
        private void Mouse()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse == null)
            {
                return;
            }
            Vector2 at = mouse.position.ReadValue();
            bool held = mouse.leftButton.isPressed;

            //[[ Held rather than pressed-this-frame: in the Editor the first click
            //   into a Game view is consumed by focus, and a first-frame test would
            //   swallow the gesture that starts the stick. ]]
            if (held && _moveFinger == -1 && _lookFinger == -1
                && !OverButtons(at) && !InHudBand(at))
            {
                if (at.x < Screen.width * 0.5f)
                {
                    _moveFinger = MouseMoveId;
                    _moveOrigin = at;
                    PlaceRing(_stickBase, at);
                }
                else
                {
                    _lookFinger = MouseLookId;
                    _lookOrigin = at;
                    _lookLast = at;
                    _lookCarry = Vector2.zero;
                    _lookMoved = false;
                    if (_lookStyle == LookStyle.Stick)
                    {
                        PlaceRing(_lookBase, at);
                    }
                }
            }

            if (_moveFinger == MouseMoveId)
            {
                if (held)
                {
                    Push(at - _moveOrigin);
                }
                else
                {
                    EndMove();
                }
            }
            if (_lookFinger == MouseLookId)
            {
                if (!held)
                {
                    EndLook();
                }
                else if (_lookStyle == LookStyle.Stick)
                {
                    PushLook(at - _lookOrigin);
                }
                else
                {
                    Drag(at);
                }
            }
        }

        /// <summary>
        /// Gives an unclaimed finger to whichever stick its side of the screen owns.
        /// </summary>
        /// <remarks>
        /// Refusals are recorded rather than recomputed: a finger that landed on a
        /// button belongs to the button for its whole life, and asking the question
        /// again next frame would hand it to a stick the moment it slid a pixel clear.
        /// </remarks>
        private void Claim(int id, Vector2 at)
        {
            if (_ignored.Contains(id))
            {
                return;
            }
            if (OverButtons(at) || InHudBand(at))
            {
                _ignored.Add(id);
                return;
            }
            if (at.x < Screen.width * 0.5f)
            {
                if (_moveFinger != -1)
                {
                    return;
                }
                _moveFinger = id;
                _moveOrigin = at;
                PlaceRing(_stickBase, at);
            }
            else
            {
                if (_lookFinger != -1)
                {
                    return;
                }
                _lookFinger = id;
                _lookLast = at;
                _lookOrigin = at;
                _lookCarry = Vector2.zero;
                _lookMoved = false;
                if (_lookStyle == LookStyle.Stick)
                {
                    PlaceRing(_lookBase, at);
                }
            }
        }

        private readonly HashSet<int> _ignored = new HashSet<int>();
        private readonly HashSet<int> _seen = new HashSet<int>();

        //[[ Built once, in the constructor. A lambda written inline in `Tick`
        //   captures `this`, and the compiler allocates a fresh delegate for that
        //   on every call -- one small piece of garbage every frame, forever. ]]
        private readonly Predicate<int> _notSeen;

        /// <summary>Drops every finger — for a pause, a menu, a scene change.</summary>
        public void Release()
        {
            EndMove();
            EndLook();
            LookPixels = Vector2.zero;
            _ignored.Clear();
        }

        /// <summary>Shows or hides the controls, dropping any finger on the way out.</summary>
        public void Show(bool on)
        {
            if (_stickBase != null)
            {
                _stickBase.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_lookBase != null)
            {
                _lookBase.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_buttonRow != null)
            {
                _buttonRow.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (!on)
            {
                Release();
            }
        }

        /// <summary>Lights a button up while its action would do something.</summary>
        public void Highlight(string label, bool on)
        {
            if (_buttonRow == null)
            {
                return;
            }
            //[[ `_buttons` is exactly what the row holds, and walking it allocates
            //   nothing. A `Query(...).ToList()` here built a new list on every call,
            //   and a host lighting a button "while its action would do something"
            //   calls this every frame. ]]
            foreach (UnityEngine.UIElements.Button b in _buttons)
            {
                if (b.text != label)
                {
                    continue;
                }
                b.style.backgroundColor = on
                    ? new Color(0.95f, 0.55f, 0.15f, 0.80f)
                    : new Color(0f, 0f, 0f, 0.38f);
                Border(b, on ? new Color(1f, 0.82f, 0.55f, 0.95f)
                             : new Color(1f, 1f, 1f, 0.38f), 2f);
                return;
            }
        }

        // ── Reading a finger ──────────────────────────────────────────────────

        private void Push(Vector2 delta)
        {
            //[[ The arithmetic is TouchResponse's, so a test can reach it without a
            //   finger. This method is the plumbing: read the finger, ask, apply. ]]
            float mag = delta.magnitude;
            float amount = TouchResponse.Deflection(mag, Reach, Dead);
            if (amount <= 0f)
            {
                Move = Vector2.zero;
                Sprint = false;
                Knob(_stickKnob, Vector2.zero);
                return;
            }
            Vector2 dir = delta / mag;
            Move = dir * TouchResponse.Walk(amount);
            Sprint = TouchResponse.Sprinting(Sprint, amount, SprintOn, SprintOff);
            Knob(_stickKnob, dir * Mathf.Min(mag, Reach));
        }

        private void Drag(Vector2 at)
        {
            Vector2 step = at - _lookLast;
            _lookLast = at;

            //[[ THE DEAD ZONE IS SPENT ONCE, not applied per frame.
            //
            //   Dropping every step below the threshold would throw away a slow
            //   deliberate turn entirely -- a finger moving two dots a frame never
            //   clears it, and the view simply refuses to move. So the distance is
            //   ACCUMULATED while it is small, and once the gesture has proven
            //   itself the carried remainder is released and every later step
            //   passes straight through. A tap turns nothing; a slow drag turns
            //   slowly, which is the point of a slow drag. ]]
            if (!_lookMoved)
            {
                _lookCarry += step;
                if (_lookCarry.magnitude < LookDeadCm * DotsPerCm)
                {
                    return;
                }
                _lookMoved = true;
                step = _lookCarry;
                _lookCarry = Vector2.zero;
            }

            LookPixels += step * _lookGain;
        }

        /// <summary>The look STICK: a deflection, curved for precision near centre.</summary>
        /// <remarks>
        /// The 1.5 power is maze's own, kept rather than re-derived: at small
        /// deflections it turns slower than linear, which is what makes lining up on
        /// a doorway possible with a thumb, and full deflection is unchanged so the
        /// top speed a player is used to is the top speed they get.
        /// </remarks>
        private void PushLook(Vector2 delta)
        {
            float mag = delta.magnitude;
            float amount = TouchResponse.Deflection(mag, Reach, Dead);
            if (amount <= 0f)
            {
                LookStick = Vector2.zero;
                Knob(_lookKnob, Vector2.zero);
                return;
            }
            Vector2 dir = delta / mag;
            LookStick = dir * TouchResponse.Look(amount);
            Knob(_lookKnob, dir * Mathf.Min(mag, Reach));
        }

        private void EndLook()
        {
            _lookFinger = -1;
            LookStick = Vector2.zero;
            _lookMoved = false;
            _lookCarry = Vector2.zero;
            Knob(_lookKnob, Vector2.zero);
            RestRing(_lookBase, right: true);
        }

        private void EndMove()
        {
            _moveFinger = -1;
            Move = Vector2.zero;
            Sprint = false;
            Knob(_stickKnob, Vector2.zero);
            RestRing(_stickBase, right: false);
        }

        // ── The visuals ───────────────────────────────────────────────────────

        private void BuildVisuals(IList<Button> buttons)
        {
            if (_root == null)
            {
                return;
            }

            _stickBase = new VisualElement { name = "touch-stick", pickingMode = PickingMode.Ignore };
            _stickBase.style.position = Position.Absolute;
            _stickBase.style.backgroundColor = new Color(0f, 0f, 0f, 0.22f);
            Border(_stickBase, new Color(1f, 1f, 1f, 0.55f), 2f);
            _stickBase.style.opacity = RestOpacity;

            _stickKnob = new VisualElement { name = "touch-knob", pickingMode = PickingMode.Ignore };
            _stickKnob.style.position = Position.Absolute;
            _stickKnob.style.backgroundColor = new Color(1f, 1f, 1f, 0.24f);
            Border(_stickKnob, new Color(1f, 1f, 1f, 0.48f), 2f);
            _stickBase.Add(_stickKnob);
            _root.Add(_stickBase);

            //[[ The look ring exists only in Stick mode. A drag host must not get a
            //   circle drawn where no circle does anything -- an affordance for a
            //   control that is not there teaches the wrong gesture, which is worse
            //   than an unmarked one that works. ]]
            if (_lookStyle == LookStyle.Stick)
            {
                _lookBase = new VisualElement { name = "touch-look", pickingMode = PickingMode.Ignore };
                _lookBase.style.position = Position.Absolute;
                _lookBase.style.backgroundColor = new Color(0f, 0f, 0f, 0.22f);
                Border(_lookBase, new Color(1f, 1f, 1f, 0.55f), 2f);
                _lookBase.style.opacity = RestOpacity;

                _lookKnob = new VisualElement { name = "touch-look-knob", pickingMode = PickingMode.Ignore };
                _lookKnob.style.position = Position.Absolute;
                _lookKnob.style.backgroundColor = new Color(1f, 1f, 1f, 0.24f);
                Border(_lookKnob, new Color(1f, 1f, 1f, 0.48f), 2f);
                _lookBase.Add(_lookKnob);
                _root.Add(_lookBase);
            }

            if (buttons != null)
            {
                _buttonRow = new VisualElement { name = "touch-buttons" };
                _buttonRow.style.position = Position.Absolute;
                _buttonRow.style.flexDirection = FlexDirection.Row;
                foreach (Button b in buttons)
                {
                    if (b.Do == null)
                    {
                        continue;
                    }
                    var el = new UnityEngine.UIElements.Button(() => b.Do()) { text = b.Label };
                    el.style.paddingLeft = 0f;
                    el.style.paddingRight = 0f;
                    el.style.backgroundColor = new Color(0f, 0f, 0f, 0.38f);
                    el.style.color = new Color(1f, 1f, 1f, 0.88f);
                    el.style.unityTextAlign = TextAnchor.MiddleCenter;
                    Border(el, new Color(1f, 1f, 1f, 0.38f), 2f);
                    _buttons.Add(el);
                    _buttonRow.Add(el);
                }
                if (_buttons.Count > 0)
                {
                    _root.Add(_buttonRow);
                }
                else
                {
                    _buttonRow = null;
                }
            }

            //[[ SIZED FROM A GEOMETRY CALLBACK, NOT FROM THE CONSTRUCTOR, and the
            //   difference is a bug this had.
            //
            //   Every measurement here is physical -- centimetres of thumb, turned
            //   into SCREEN pixels by the display's DPI. UI Toolkit lays out in
            //   PANEL points, and the two are the same number only while the panel
            //   is ConstantPixelSize at scale 1. The moment a host scales its panel
            //   to make an authored-for-desktop HUD legible in a hand -- which is
            //   exactly what a touch host does -- they diverge by that scale factor,
            //   and a stick built in screen pixels comes out twice the size it was
            //   asked for.
            //
            //   The conversion needs `worldBound`, which is zero until the panel has
            //   laid out at least once, so it cannot be done in the constructor at
            //   all. Doing it on the event also means a rotation or a resize
            //   re-measures rather than keeping a landscape stick on a portrait
            //   screen. ]]
            _root.RegisterCallback<GeometryChangedEvent>(_ => ApplySizes());
            ApplySizes();
        }

        /// <summary>
        /// Puts the physical sizes onto the elements, in the panel's own units.
        /// </summary>
        private void ApplySizes()
        {
            if (_stickBase == null)
            {
                return;
            }
            //[[ Panel points per screen pixel. Before the first layout this is 1,
            //   which is wrong but harmless -- the callback runs again with the real
            //   number the moment there is one. ]]
            float s = PanelScale;
            float reach = Reach * s;
            float d = reach * 2f;

            //[[ Adopted art keeps every size its own stylesheet gave it; only where
            //   the rings REST is still this class's business, and even that is left
            //   alone when the host has laid them out. ]]
            if (_adopted)
            {
                return;
            }

            _stickBase.style.width = d;
            _stickBase.style.height = d;
            Round(_stickBase, d);
            if (_moveFinger == -1)
            {
                RestRing(_stickBase, right: false);
            }

            float k = reach * 0.78f;
            _stickKnob.style.width = k;
            _stickKnob.style.height = k;
            _stickKnob.style.left = reach - k * 0.5f;
            _stickKnob.style.top = reach - k * 0.5f;
            Round(_stickKnob, k);

            if (_lookBase != null)
            {
                _lookBase.style.width = d;
                _lookBase.style.height = d;
                Round(_lookBase, d);
                if (_lookFinger == -1)
                {
                    RestRing(_lookBase, right: true);
                }
                _lookKnob.style.width = k;
                _lookKnob.style.height = k;
                _lookKnob.style.left = reach - k * 0.5f;
                _lookKnob.style.top = reach - k * 0.5f;
                Round(_lookKnob, k);
            }

            if (_buttonRow == null)
            {
                return;
            }
            //[[ Above the look ring when there is one, because both want the
            //   bottom-right corner and a button under a resting ring is a button a
            //   thumb reaches for and misses. ]]
            Vector4 safe = SafeInset;
            _buttonRow.style.right = reach * 0.6f + safe.y;
            _buttonRow.style.bottom =
                (_lookBase != null ? reach * 2.9f : reach * 0.6f) + safe.z;
            //[[ A centimetre across at minimum: the size a finger hits without
            //   looking, and the number every platform's own guidance lands on. A
            //   fraction of the screen gets it wrong on a phone and on a tablet in
            //   opposite directions. ]]
            //[[ 0.85 cm, down from a centimetre. The guidance number is a MINIMUM
            //   for a target you must not miss; these three sit in a corner with
            //   nothing near them and were reading as furniture at full size. ]]
            float w = Mathf.Max(0.85f * DotsPerCm * s, reach * 0.95f);
            foreach (UnityEngine.UIElements.Button el in _buttons)
            {
                el.style.width = w;
                el.style.height = w;
                el.style.marginLeft = w * 0.18f;
                el.style.fontSize = Mathf.Max(11f, w * 0.26f);
                Round(el, w);
            }
        }

        /// <summary>Is this touch up where the host's own HUD lives?</summary>
        private bool InHudBand(Vector2 screenPoint)
        {
            if (HudBandTop > 0f && screenPoint.y > Screen.height * (1f - HudBandTop))
            {
                return true;
            }
            return HudBandBottom > 0f && screenPoint.y < Screen.height * HudBandBottom;
        }

        /// <summary>Is this touch inside the button row, which owns its own taps?</summary>
        private bool OverButtons(Vector2 screenPoint)
        {
            if (_buttonRow == null)
            {
                return false;
            }
            Rect r = _buttonRow.worldBound;
            if (r.width < 1f)
            {
                return false;
            }
            Vector2 p = ToPanel(screenPoint);
            //[[ Grown by a few millimetres: a finger that lands just outside a button
            //   still meant the button, and would otherwise start a look drag whose
            //   first delta is the whole width of the tap. ]]
            float slop = 0.35f * DotsPerCm * PanelScale;
            r.xMin -= slop;
            r.yMin -= slop;
            r.xMax += slop;
            r.yMax += slop;
            return r.Contains(p);
        }

        /// <summary>Brings a ring to the thumb, so nothing has to be aimed for.</summary>
        private void PlaceRing(VisualElement ring, Vector2 screenPoint)
        {
            if (ring == null)
            {
                return;
            }
            Vector2 p = ToPanel(screenPoint);
            float d = ring.worldBound.width > 1f
                ? ring.worldBound.width
                : Reach * PanelScale * 2f;
            //[[ Cleared, because a ring at rest is anchored to its own corner and an
            //   element with both edges pinned is stretched rather than moved. ]]
            ring.style.bottom = StyleKeyword.Null;
            ring.style.right = StyleKeyword.Null;
            ring.style.left = p.x - d * 0.5f;
            ring.style.top = p.y - d * 0.5f;
            ring.style.opacity = ActiveOpacity;
        }

        /// <summary>Puts a ring back in its resting corner.</summary>
        private void RestRing(VisualElement ring, bool right)
        {
            if (ring == null || _adopted)
            {
                //[[ An adopted ring returns to where its stylesheet puts it, which
                //   is what clearing the inline overrides does. Writing our own
                //   corner would move a host's carefully placed art on first
                //   release. ]]
                if (ring != null)
                {
                    ring.style.left = StyleKeyword.Null;
                    ring.style.top = StyleKeyword.Null;
                    ring.style.right = StyleKeyword.Null;
                    ring.style.bottom = StyleKeyword.Null;
                }
                return;
            }
            float reach = Reach * PanelScale;
            Vector4 safe = SafeInset;
            ring.style.top = StyleKeyword.Null;
            ring.style.bottom = reach * 0.6f + safe.z;
            if (right)
            {
                ring.style.left = StyleKeyword.Null;
                ring.style.right = reach * 0.6f + safe.y;
            }
            else
            {
                ring.style.right = StyleKeyword.Null;
                ring.style.left = reach * 0.6f + safe.x;
            }
            ring.style.opacity = RestOpacity;
        }

        private void Knob(VisualElement knob, Vector2 screenOffset)
        {
            if (knob == null)
            {
                return;
            }
            //[[ Y flips: the screen counts up and the panel counts down. ]]
            float s = PanelScale;
            knob.style.translate = new StyleTranslate(
                new Translate(screenOffset.x * s, -screenOffset.y * s));
        }

        /// <summary>Screen pixels (bottom-left origin) → panel points (top-left).</summary>
        private Vector2 ToPanel(Vector2 screenPoint)
        {
            Rect root = _root != null ? _root.worldBound : Rect.zero;
            return TouchResponse.ToPanel(screenPoint, root, Screen.width, Screen.height);
        }

        /// <summary>Panel points per screen pixel — 1 unless the panel scales.</summary>
        private float PanelScale
        {
            get
            {
                Rect root = _root != null ? _root.worldBound : Rect.zero;
                return root.width < 1f ? 1f : root.width / Mathf.Max(1f, Screen.width);
            }
        }

        private static void Round(VisualElement el, float d)
        {
            el.style.borderTopLeftRadius = d;
            el.style.borderTopRightRadius = d;
            el.style.borderBottomLeftRadius = d;
            el.style.borderBottomRightRadius = d;
        }

        private static void Border(VisualElement el, Color c, float w)
        {
            el.style.borderTopColor = c;
            el.style.borderBottomColor = c;
            el.style.borderLeftColor = c;
            el.style.borderRightColor = c;
            el.style.borderTopWidth = w;
            el.style.borderBottomWidth = w;
            el.style.borderLeftWidth = w;
            el.style.borderRightWidth = w;
        }
    }
}
