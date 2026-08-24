using UnityEngine;

namespace ArcadeControls
{
    /// <summary>
    /// The arithmetic of how a finger becomes a movement: dead zones, curves,
    /// hysteresis, and the conversions between the three units this lives in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Pure, and split out so it can be ASSERTED.</b> Every number in here was
    /// tuned by reasoning and then shipped to a device unverified, because the
    /// containing class only reaches this code through real touches — and a
    /// touchscreen is exactly what a test does not have. A Simulator will not take a
    /// synthesised tap and a batchmode Editor has no fingers, so "does the stick
    /// respond correctly" had no cheap answer at all and was being answered by
    /// photographing the screen.
    /// </para>
    /// <para>
    /// It is arithmetic. It needs no device, no scene and no frame, and the two real
    /// defects this module shipped in its first hour — screen pixels used where panel
    /// points were meant, and a look dead zone that silently ate slow turns — are both
    /// visible from here in milliseconds.
    /// </para>
    /// </remarks>
    public static class TouchResponse
    {
        /// <summary>
        /// How far a stick is pushed, 0 at the dead zone and 1 at full reach.
        /// </summary>
        /// <remarks>
        /// Remapped FROM the dead zone rather than from zero, so the first millimetre
        /// past it is a crawl instead of a jump to a quarter speed. Everything beyond
        /// full reach is full reach: a thumb that slides off the ring keeps walking
        /// rather than stopping dead.
        /// </remarks>
        public static float Deflection(float magnitude, float reach, float dead)
        {
            if (magnitude < dead)
            {
                return 0f;
            }
            float span = reach - dead;
            if (span <= 0f)
            {
                return magnitude >= reach ? 1f : 0f;
            }
            return Mathf.Clamp01((Mathf.Min(magnitude, reach) - dead) / span);
        }

        /// <summary>The walk curve: precision low down, full speed at full push.</summary>
        /// <remarks>
        /// 1.4 rather than 2: squaring makes the first two thirds of a thirteen
        /// millimetre travel feel dead, and linear gives no fine control at all.
        /// Both ends are fixed points, so full deflection is still exactly full speed.
        /// </remarks>
        public static float Walk(float deflection)
        {
            return Mathf.Pow(Mathf.Clamp01(deflection), 1.4f);
        }

        /// <summary>The look curve, for a rate-based look stick.</summary>
        /// <remarks>
        /// 1.5, which is maze's own number kept rather than re-derived: at small
        /// deflections it turns slower than linear, which is what makes lining up on
        /// a doorway possible with a thumb.
        /// </remarks>
        public static float Look(float deflection)
        {
            return Mathf.Pow(Mathf.Clamp01(deflection), 1.5f);
        }

        /// <summary>
        /// Whether a stick is being run rather than walked, with hysteresis.
        /// </summary>
        /// <remarks>
        /// Two thresholds, because a thumb held at the edge of a ring wanders by a
        /// few percent and one threshold makes that wander audible: the pace flickers
        /// between walk and run several times a second while the player is doing
        /// nothing. Engages high, releases lower, and in between it keeps whatever it
        /// was — which is the whole of what hysteresis means and the only part a test
        /// can check.
        /// </remarks>
        public static bool Sprinting(bool wasSprinting, float deflection, float on, float off)
        {
            return deflection >= (wasSprinting ? off : on);
        }

        /// <summary>Dots per centimetre, from a display's DPI.</summary>
        /// <remarks>
        /// A device that declines to report its DPI is assumed to be a 160 dpi phone:
        /// guessing low makes controls slightly large rather than unusably small, and
        /// only one of those can be recovered from by a player.
        /// </remarks>
        public static float DotsPerCm(float reportedDpi)
        {
            return (reportedDpi > 1f ? reportedDpi : 160f) / 2.54f;
        }

        /// <summary>Screen diagonal in inches.</summary>
        public static float Diagonal(int widthPx, int heightPx, float reportedDpi)
        {
            float dpi = reportedDpi > 1f ? reportedDpi : 160f;
            return Mathf.Sqrt(widthPx * (float)widthPx + heightPx * (float)heightPx) / dpi;
        }

        /// <summary>
        /// What to multiply a raw finger drag by so the view turns
        /// <paramref name="degreesPerCm"/> per centimetre, given a host that thinks
        /// in degrees per pixel.
        /// </summary>
        /// <remarks>
        /// <b>The bug this function is named after.</b> Handing raw finger pixels
        /// straight to a mouse's degrees-per-pixel turns the view at the wrong rate by
        /// the ratio of the two devices' resolutions — on a 326 ppi phone against a
        /// 96 ppi monitor that is a factor of three and a bit, in the slow direction,
        /// and the only remedy available to a player is to keep swiping.
        /// </remarks>
        public static float LookGain(float hostDegreesPerPixel, float degreesPerCm, float dotsPerCm)
        {
            float wantPerDot = degreesPerCm / Mathf.Max(0.0001f, dotsPerCm);
            return wantPerDot / Mathf.Max(0.0001f, hostDegreesPerPixel);
        }

        /// <summary>
        /// Screen pixels (origin bottom-left) → panel points (origin top-left).
        /// </summary>
        /// <remarks>
        /// <b>The other bug worth a test.</b> UI Toolkit lays out in panel points and
        /// touches arrive in screen pixels, and the two are equal only while a panel
        /// is ConstantPixelSize at scale 1. A touch host almost always scales its
        /// panel — that is how an authored-for-desktop HUD is made legible in a hand
        /// — at which point every size and every position computed in one unit and
        /// applied in the other is out by that factor. The first version of this
        /// module drew its sticks at twice their intended size for exactly this
        /// reason.
        /// </remarks>
        public static Vector2 ToPanel(Vector2 screenPoint, Rect panelBound,
                                      int screenWidth, int screenHeight)
        {
            if (panelBound.width < 1f || panelBound.height < 1f)
            {
                return screenPoint;
            }
            float sx = panelBound.width / Mathf.Max(1, screenWidth);
            float sy = panelBound.height / Mathf.Max(1, screenHeight);
            return new Vector2(screenPoint.x * sx, (screenHeight - screenPoint.y) * sy);
        }
    }
}
