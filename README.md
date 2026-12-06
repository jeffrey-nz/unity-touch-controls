# unity-touch-controls

First-person touch controls for the arcade Unity games: a floating stick to walk
with, a drag to look with, and a row of buttons. One assembly,
`ArcadeControls.Runtime`, with no reference to any game.

```
git submodule add https://github.com/jeffrey-nz/unity-touch-controls.git Assets/TouchControls
```

Then reference `ArcadeControls.Runtime` from the assembly that owns your HUD.

## Using it

```csharp
if (TouchSticks.Present)
{
    TouchSticks.FitPanel(doc.panelSettings);          // make a desktop HUD legible in a hand
    _touch = new TouchSticks(doc.rootVisualElement,   // the panel it draws into
                             buttons,                 // label + Action, in order
                             mouseDegreesPerPixel);   // your existing look sensitivity
}

// once a frame, before you move anything
_touch?.Tick();
LookBy(_touch.LookPixels);       // wherever your mouse delta goes
Walk(_touch.Move, _touch.Sprint);
```

`Show(false)` on pause — it drops every finger as well as hiding the rings.
`Highlight("USE", true)` lights a button while its action would do something.

## The one idea in here

**Everything a thumb touches is measured in centimetres.** That is the whole
difference between controls that transfer between devices and controls that have
to be re-tuned for each one:

- A stick sized as a fraction of the screen is 1.08 cm across on an iPhone 11 and
  2.6 cm on a 12.9" iPad — one twitchy, the other out of reach — from a line that
  looks resolution-independent and is not.
- A look sensitivity in degrees-per-pixel turns more than three times slower on a
  326 ppi phone than on a 96 ppi monitor for the same movement of the hand. This
  is why handing raw finger pixels to a mouse sensitivity feels broken rather
  than merely wrong.
- A button under a fingertip needs about a centimetre whatever the screen is.

So the constants are `StickReachCm`, `LookDegreesPerCm`, `LookDeadCm`, and
`LookGain()` converts into whatever units the host already thinks in.

## Two traps it exists to remember

**Screen pixels are not panel points.** UI Toolkit lays out in panel units, and
those equal screen pixels only while the panel is `ConstantPixelSize` at scale 1.
A touch host almost always scales its panel — that is what `FitPanel` does — so
sizes are applied from a `GeometryChangedEvent`, when the scale is actually
known, and never from the constructor, where `worldBound` is still zero.

**A look dead zone is spent once, not applied per frame.** Dropping every step
below the threshold throws away a slow deliberate turn entirely: a finger moving
two dots a frame never clears it and the view simply refuses to move. The
distance accumulates while it is small, and once the gesture has proven itself
every later step passes straight through.

## Consumers

`zombie-escape` · `maze`

## Licence

MIT: see [LICENSE](LICENSE).
