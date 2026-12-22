using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace UsagePeek
{
    internal struct PetMotionDynamics
    {
        internal float WalkAnticipation;
        internal float WalkStop;
        internal float InertiaX;
        internal float InertiaY;
        internal float TurnImpulse;
        internal float NervousBlend;
        internal float HappyBlend;
        internal float HappyProgress;
        internal bool UseExternalBlends;
    }

    // A single texture is skinned to local joints. Every requested time is
    // evaluated continuously; there are no pose indices or image transitions.
    internal sealed class PetRigAnimation : IDisposable
    {
        private readonly PetAppearance appearance;
        private readonly float forwardSign;
        private readonly int MeshColumns;
        private readonly int MeshRows;
        private readonly bool separateBoots;
        private readonly bool isMilkFrog;
        private const float Padding = 0.055f;
        private const float ModelScale = 1f - Padding * 2f;
        private const float PettingStrokeCount = 3f;
        private readonly Bitmap source;
        private readonly Rectangle sourceBounds;
        private readonly Bone[] bones;
        private readonly Eye[] eyes;
        private readonly float faceRoll;
        private readonly double walkingFrequency;
        private readonly double workingFrequency;
        private readonly float[] weights;
        private readonly float[] mappedX;
        private readonly float[] mappedY;
        private readonly BoneTransform[] transforms;
        private readonly int[] columns;
        private readonly int[] rows;
        private Bitmap rendered;
        private int[] texture;
        private int[] pixels;
        private int textureStride;
        private int width;
        private int height;
        private float blink;
        private RectangleF eyelidBounds;

        internal Rectangle ArtworkBounds { get; private set; }
        internal float ViewerGlance { get; set; }
#if USAGEPEEK_QA
        internal float? EyelidClosureForTesting { get; set; }
        internal float? ClosingRollForTesting { get; set; }
#endif

        // The source remains owned by the caller. Render returns a bitmap owned
        // by this rig; callers draw it immediately and must not dispose it.
        internal PetRigAnimation(Bitmap source, Rectangle sourceBounds,
            PetAppearance appearance)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (sourceBounds.Width <= 0 || sourceBounds.Height <= 0 ||
                !new Rectangle(Point.Empty, source.Size).Contains(sourceBounds))
                throw new ArgumentOutOfRangeException("sourceBounds");
            this.source = source;
            this.sourceBounds = sourceBounds;
            this.appearance = appearance;
            // ClaudeGirl's original artwork faces left (-X); other characters face right/front (+X).
            forwardSign = appearance == PetAppearance.ClaudeGirl ? -1f : 1f;
            // The two narrow boots need separate influence regions. Other
            // characters retain their existing mesh and rendering cost.
            separateBoots = appearance == PetAppearance.ClaudeGirl;
            isMilkFrog = appearance == PetAppearance.MilkFrog;
            MeshColumns = separateBoots ? 64 : 32;
            MeshRows = MeshColumns;
            columns = new int[MeshColumns + 1];
            rows = new int[MeshRows + 1];
            walkingFrequency = appearance == PetAppearance.ClaudeGirl ? 1.45d :
                appearance == PetAppearance.MilkFrog ? 1.35d :
                appearance == PetAppearance.PhoebeChibi ? 1.55d : 1.05d;
            workingFrequency = appearance == PetAppearance.ClaudeGirl ? 4.4d :
                appearance == PetAppearance.PhoebeChibi ? 8.8d :
                appearance == PetAppearance.MilkFrog ? 6.8d : 5.7d;
            bones = CreateBones(appearance);
            eyes = CreateEyes(appearance);
            faceRoll = eyes.Length > 1 ? (float)(Math.Atan2(eyes[1].SourceY - eyes[0].SourceY,
                eyes[1].SourceX - eyes[0].SourceX) * 180d / Math.PI) : 0f;
            PrepareLashProfiles();
            transforms = new BoneTransform[bones.Length];
            int points = (MeshColumns + 1) * (MeshRows + 1);
            mappedX = new float[points];
            mappedY = new float[points];
            weights = new float[points * bones.Length];
        }

        private void PrepareMeshWeights()
        {
            for (int row = 0; row <= MeshRows; row++)
                for (int column = 0; column <= MeshColumns; column++)
                {
                    int point = row * (MeshColumns + 1) + column;
                    // The raster cells use rounded pixel boundaries. Evaluate
                    // weights at those same points, including after DPI changes.
                    float x = columns[column] / (float)width;
                    float y = rows[row] / (float)height;
                    float bootBlend = 0f, rightBoot = 0f;
                    if (separateBoots)
                    {
                        float sourceX = sourceBounds.X + (x - Padding) / ModelScale * sourceBounds.Width;
                        float sourceY = sourceBounds.Y + (y - Padding) / ModelScale * sourceBounds.Height;
                        // Blend below the ankles, only around the actual boots.
                        // An unrestricted half-plane folds the empty canvas.
                        bootBlend = SmoothStep((sourceY / source.Height - .885f) / .055f) *
                            SmoothStep((sourceX - 460f) / 70f) *
                            SmoothStep((790f - sourceX) / 70f) *
                            SmoothStep((1340f - sourceY) / 80f);
                        float divider = 642f - 1.1f * Math.Max(0f, Math.Min(sourceY, 1225f) - 1175f);
                        rightBoot = SmoothStep((sourceX - divider + 24f) / 48f);
                    }
                    float total = 0f;
                    for (int joint = 0; joint < bones.Length; joint++)
                    {
                        Bone bone = bones[joint];
                        float dx = (x - bone.CenterX) / bone.RadiusX;
                        float dy = (y - bone.CenterY) / bone.RadiusY;
                        float weight = Math.Max(0f, 1f - dx * dx - dy * dy);
                        weight *= weight;
                        if (bootBlend > 0f)
                        {
                            if (bone.Name == "LeftFoot")
                                weight = weight * (1f - bootBlend) + (1f - rightBoot) * bootBlend;
                            else if (bone.Name == "RightFoot")
                                weight = weight * (1f - bootBlend) + rightBoot * bootBlend;
                            else weight *= 1f - bootBlend;
                        }
                        weights[point * bones.Length + joint] = weight;
                        total += weight;
                    }
                    if (total > 1f)
                        for (int joint = 0; joint < bones.Length; joint++)
                            weights[point * bones.Length + joint] /= total;
                }
        }

        internal static float EvaluatePettingContact(float progress)
        {
            float clamped = Math.Max(0f, Math.Min(1f, progress));
            if (clamped >= 1f) return 0f;
            float repeated = clamped * PettingStrokeCount;
            float strokeProgress = repeated - (float)Math.Floor(repeated);
            if (strokeProgress <= 0.40f) return SmoothStep(strokeProgress / 0.40f);
            if (strokeProgress <= 0.58f) return 1f;
            return 1f - SmoothStep((strokeProgress - 0.58f) / 0.42f);
        }

        internal static void EvaluatePettingEnvelope(float progress, out float press, out float rebound)
        {
            float clamped = Math.Max(0f, Math.Min(1f, progress));
            if (clamped >= 1f)
            {
                press = 0f;
                rebound = 0f;
                return;
            }
            float repeated = clamped * PettingStrokeCount;
            float strokeProgress = repeated - (float)Math.Floor(repeated);
            float endFade = clamped > 0.92f ? 1f - SmoothStep((clamped - 0.92f) / 0.08f) : 1f;
            if (strokeProgress <= 0.40f)
            {
                press = SmoothStep(strokeProgress / 0.40f) * endFade;
                rebound = 0f;
            }
            else if (strokeProgress <= 0.58f)
            {
                press = endFade;
                rebound = 0f;
            }
            else if (strokeProgress <= 0.82f)
            {
                float t = SmoothStep((strokeProgress - 0.58f) / 0.24f);
                press = (1f - t) * endFade;
                rebound = t * endFade;
            }
            else
            {
                float t = SmoothStep((strokeProgress - 0.82f) / 0.18f);
                press = 0f;
                rebound = (1f - t) * endFade;
            }
        }

        internal Bitmap Render(int width, int height, double timeSeconds,
            float walkingAmount, PetMood mood, float pettingProgress, float workingAmount = 0f)
        {
            return RenderWithDynamics(width, height, timeSeconds, walkingAmount, mood,
                pettingProgress, workingAmount, default(PetMotionDynamics));
        }

        internal Bitmap RenderWithDynamics(int width, int height, double timeSeconds,
            float walkingAmount, PetMood mood, float pettingProgress, float workingAmount,
            PetMotionDynamics dynamics)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException("width");
            if (rendered == null || this.width != width || this.height != height)
                PrepareSurface(width, height);
            walkingAmount = Math.Max(0f, Math.Min(1f, walkingAmount));
            workingAmount = Math.Max(0f, Math.Min(1f, workingAmount));
            double time = Math.Max(0d, timeSeconds);
            double cycle = time * walkingFrequency * Math.PI * 2d;
            float nervousBlend = dynamics.UseExternalBlends
                ? Math.Max(0f, Math.Min(1f, dynamics.NervousBlend))
                : (mood == PetMood.Nervous ? 1f : 0f);
            float happyBlend = dynamics.UseExternalBlends
                ? Math.Max(0f, Math.Min(1f, dynamics.HappyBlend))
                : (mood == PetMood.Happy ? 1f : 0f);
            float walkAnticipation = Math.Max(0f, Math.Min(1f, dynamics.WalkAnticipation));
            float walkStop = Math.Max(0f, Math.Min(1f, dynamics.WalkStop));
            float inertiaX = Math.Max(-1.5f, Math.Min(1.5f, dynamics.InertiaX));
            float inertiaY = Math.Max(-1.5f, Math.Min(1.5f, dynamics.InertiaY));
            float turnImpulse = Math.Max(-1.5f, Math.Min(1.5f, dynamics.TurnImpulse));
            float petPress = 0f, petRebound = 0f;
            if (pettingProgress >= 0f)
                EvaluatePettingEnvelope(pettingProgress, out petPress, out petRebound);

            double breath = time * (1.65d + nervousBlend * 1.55d);
            double workPhase = time * workingFrequency;
            double blinkPhase = time % 4.4d;
            blink = blinkPhase >= 3.83d && blinkPhase < 4.07d
                ? (float)Math.Pow(Math.Sin((blinkPhase - 3.83d) / 0.24d * Math.PI), 2d)
                : 0f;
            if (pettingProgress >= 0f)
            {
                float petEyeCurve = (float)Math.Sin(Math.Min(1f, pettingProgress) * Math.PI);
                blink = Math.Max(blink, Math.Min(0.96f, petEyeCurve * (0.86f + petPress * 0.10f)));
            }
#if USAGEPEEK_QA
            if (EyelidClosureForTesting.HasValue)
                blink = Math.Max(0f, Math.Min(1f, EyelidClosureForTesting.Value));
#endif

            float happyFade = happyBlend;
            if (dynamics.UseExternalBlends && happyBlend > 0f && dynamics.HappyProgress > 0.84f)
                happyFade *= 1f - SmoothStep((dynamics.HappyProgress - 0.84f) / 0.16f);

            for (int joint = 0; joint < bones.Length; joint++)
            {
                Bone bone = bones[joint];
                string name = bone.Name;
                bool isHead = name == "Head";
                bool isBody = name == "Body";
                bool isHand = name == "LeftHand" || name == "RightHand";
                bool isWing = name == "LeftWing" || name == "RightWing";
                bool isTail = name == "Tail";
                bool isHair = name == "HairLeft" || name == "HairRight" || name == "Braid";
                bool isHat = name == "Hat" || name == "Pompom";
                bool isSkirt = name == "Skirt";

                float idle = (float)Math.Sin(breath + bone.Phase);
                float stride = (float)Math.Sin(cycle + bone.Phase);
                float lift = bone.IsFoot
                    ? Math.Max(0f, (float)Math.Cos(cycle + bone.Phase))
                    : (float)Math.Cos(cycle + bone.Phase);
                // Keep lift velocity continuous (C1) when a foot touches down or lifts off.
                if (bone.IsFoot) lift *= lift;

                float degrees = bone.IdleAngle * idle;
                float shiftX = bone.IdleTravelX * idle;
                float shiftY = bone.IdleTravelY * idle;
                float scaleX = 1f + bone.BreathX * idle;
                float scaleY = 1f + bone.BreathY * idle;

                // Character-specific gait choreography with anticipation, effort, and follow-through.
                if (appearance == PetAppearance.WhaleMaid)
                {
                    // Lying belly-scoot: forearms brace & push first, body/head follow, braid & tail lag.
                    if (isHand)
                    {
                        float brace = (float)Math.Sin(cycle + bone.Phase);
                        float push = (float)Math.Cos(cycle + bone.Phase);
                        float pressDown = Math.Max(0f, brace);
                        pressDown *= pressDown;
                        float recover = Math.Max(0f, -brace);
                        recover *= recover;
                        degrees += walkingAmount * (bone.WalkAngle * brace - 1.4f * push);
                        shiftX += walkingAmount * (bone.WalkTravelX * brace);
                        shiftY += walkingAmount * (0.0065f * pressDown - bone.WalkLiftY * 0.45f * recover);
                        // Anticipation: forearms brace down before body scoots; stop: settle softly onto belly.
                        shiftY += walkAnticipation * 0.0075f + walkStop * 0.0045f;
                        shiftX += walkAnticipation * 0.005f;
                        degrees += walkAnticipation * 3.2f - walkStop * 1.4f;
                    }
                    else if (isBody)
                    {
                        float scootPhase = (float)(cycle - 0.62d);
                        float surge = (float)Math.Sin(scootPhase);
                        float prop = Math.Max(0f, (float)Math.Sin(scootPhase + 0.35d));
                        prop *= prop;
                        degrees += walkingAmount * (bone.WalkAngle * surge);
                        shiftX += walkingAmount * (bone.WalkTravelX * surge);
                        shiftY -= walkingAmount * (bone.WalkLiftY * prop);
                        // Subtle belly load during anticipation and gentle settle when stopping.
                        shiftY += walkAnticipation * 0.004f + walkStop * 0.0055f + inertiaY * 0.005f;
                        scaleY -= walkAnticipation * 0.014f + walkStop * 0.016f;
                        scaleX += walkAnticipation * 0.010f + walkStop * 0.012f;
                    }
                    else if (isHead)
                    {
                        float headPhase = (float)(cycle - 0.45d);
                        float headProp = Math.Max(0f, (float)Math.Sin(headPhase + 0.4d));
                        headProp *= headProp;
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Sin(headPhase));
                        shiftX += walkingAmount * (bone.WalkTravelX * (float)Math.Sin(headPhase));
                        shiftY -= walkingAmount * (bone.WalkLiftY * headProp);
                        shiftY += -walkAnticipation * 0.0035f + walkStop * 0.0045f + inertiaY * 0.004f;
                        degrees += walkAnticipation * 1.6f;
                    }
                    else if (isTail)
                    {
                        // Tail rises ABOVE its pivot: trailing backward (-X) rotates CCW (< 0).
                        float tailPhase = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Sin(tailPhase)) +
                            inertiaX * 8.5f + turnImpulse * 5.0f;
                        shiftX += walkingAmount * (bone.WalkTravelX * (float)Math.Sin(tailPhase)) +
                            inertiaX * 0.006f;
                        shiftY -= walkingAmount * (bone.WalkLiftY * (float)Math.Cos(tailPhase));
                    }
                    else
                    {
                        // Braid & left hair hang BELOW their pivots: trailing backward (-X) rotates CW (> 0).
                        float lagPhase = (float)(cycle - bone.Phase);
                        float dragScale = name == "Braid" ? 6.5f : 4.2f;
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Sin(lagPhase)) -
                            inertiaX * dragScale - turnImpulse * (dragScale * 0.6f);
                        shiftX += walkingAmount * (bone.WalkTravelX * (float)Math.Sin(lagPhase)) +
                            inertiaX * 0.005f;
                        shiftY -= walkingAmount * (bone.WalkLiftY * (float)Math.Cos(lagPhase));
                    }
                }
                else if (appearance == PetAppearance.PhoebeChibi)
                {
                    // Seated scooting kicks: feet kick forward cleanly, body bounces seated, pompom trails with inertia, gentle seated press-down on stop.
                    float doubleBeat = (float)Math.Cos(cycle * 2d);
                    if (bone.IsFoot)
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY -= walkingAmount * bone.WalkLiftY * lift;
                        shiftY += walkAnticipation * 0.003f + walkStop * 0.003f;
                    }
                    else if (isBody)
                    {
                        float scootLift = (float)Math.Sin(cycle);
                        scootLift *= scootLift;
                        degrees += walkingAmount * (bone.WalkAngle * stride + 1.0f * (float)Math.Sin(cycle * 2d));
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY += walkingAmount * (0.0055f * doubleBeat - bone.WalkLiftY * 0.45f * scootLift);
                        // Anticipation crouch and soft seated settle press on stop.
                        float seatSquash = walkAnticipation * 0.65f + walkStop * 1.0f;
                        shiftY += seatSquash * 0.0085f + inertiaY * 0.006f;
                        scaleY -= seatSquash * 0.024f;
                        scaleX += seatSquash * 0.018f;
                    }
                    else if (isHead)
                    {
                        float headLag = (float)(cycle - 0.35d);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(headLag);
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(headLag);
                        shiftY += walkingAmount * (0.004f * (float)Math.Cos(cycle * 2d - 0.3d)) +
                            (walkAnticipation * 0.005f + walkStop * 0.0075f + inertiaY * 0.005f);
                    }
                    else if (name == "Hat")
                    {
                        // Hat sits ABOVE pivot: backward inertia (-X) rotates CCW (< 0).
                        float hatLag = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(hatLag) +
                            inertiaX * 5.2f + turnImpulse * 3.5f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(hatLag) +
                            inertiaX * 0.004f;
                        shiftY += walkingAmount * (-bone.WalkLiftY * (float)Math.Cos(hatLag)) +
                            walkStop * 0.006f + inertiaY * 0.007f;
                    }
                    else if (name == "Pompom")
                    {
                        // Pompom hangs BELOW & LEFT of pivot: backward lag (-X) rotates CW (> 0).
                        float pomLag = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(pomLag) -
                            inertiaX * 11.5f - turnImpulse * 7.5f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(pomLag) +
                            inertiaX * 0.011f;
                        shiftY += walkingAmount * (-bone.WalkLiftY * (float)Math.Cos(pomLag)) -
                            inertiaY * 0.010f + walkStop * 0.005f;
                    }
                    else
                    {
                        float hairLag = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(hairLag) -
                            inertiaX * 4.2f - turnImpulse * 3.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(hairLag);
                        shiftY += walkingAmount * (-bone.WalkLiftY * (float)Math.Cos(hairLag)) +
                            walkStop * 0.004f;
                    }
                }
                else if (appearance == PetAppearance.ChatGptGirl)
                {
                    // Light floating dragon girl: wings lead -> body rises & glides -> tail & hair trail sequentially.
                    if (isWing)
                    {
                        // Asymmetric buoyant flap: crisp downstroke, airy upstroke.
                        float flap = (float)(Math.Sin(cycle) + 0.18d * Math.Sin(cycle * 2d - 0.5d));
                        float wingSign = name == "LeftWing" ? 1f : -1f;
                        degrees += walkingAmount * (bone.WalkAngle * flap) +
                            walkAnticipation * (wingSign * 7.0f) +
                            walkStop * (wingSign * 3.5f) -
                            inertiaY * (wingSign * 4.0f);
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(cycle);
                        shiftY -= walkingAmount * bone.WalkLiftY * (float)Math.Cos(cycle);
                    }
                    else if (isBody)
                    {
                        // Body rises right after wing downstroke and pitches gently forward into the glide.
                        float glidePhase = (float)(cycle - 0.65d);
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Sin(glidePhase) + 1.6f) -
                            walkStop * 1.6f + inertiaX * 1.8f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(glidePhase);
                        shiftY -= walkingAmount * bone.WalkLiftY * (0.45f + 0.55f * (float)Math.Sin(glidePhase));
                        shiftY += walkAnticipation * 0.005f + inertiaY * 0.006f;
                    }
                    else if (isHead)
                    {
                        float headPhase = (float)(cycle - 0.80d);
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Sin(headPhase) + 0.9f) -
                            walkStop * 1.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(headPhase);
                        shiftY -= walkingAmount * bone.WalkLiftY * (0.4f + 0.6f * (float)Math.Sin(headPhase));
                        shiftY += walkAnticipation * 0.003f + inertiaY * 0.004f;
                    }
                    else if (isTail)
                    {
                        // Tail follows behind wing & body undulation like a floating rudder.
                        float tailPhase = (float)(cycle - 1.45d);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(tailPhase) -
                            inertiaX * 8.0f - turnImpulse * 5.5f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(tailPhase) +
                            inertiaX * 0.007f;
                        shiftY -= walkingAmount * bone.WalkLiftY * (float)Math.Cos(tailPhase) +
                            inertiaY * 0.006f;
                    }
                    else if (isHair)
                    {
                        float hairPhase = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(hairPhase) -
                            inertiaX * 5.0f - turnImpulse * 4.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(hairPhase) +
                            inertiaX * 0.004f;
                        shiftY -= walkingAmount * bone.WalkLiftY * (float)Math.Cos(hairPhase);
                    }
                    else
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY -= walkingAmount * bone.WalkLiftY * lift;
                    }
                }
                else if (appearance == PetAppearance.ClaudeGirl)
                {
                    // Small alternating footsteps, body weight transfer over planted boot, steady book, trailing skirt & hair.
                    float weightShift = (float)Math.Cos(cycle);
                    // Lowest on touchdown (phase 0.25/0.75, cos(2*cycle)=-1), gently rising during foot lift (0.0/0.5)
                    // so the skirt lifts with the stepping boot and keeps the ankle mesh unfolded even at 105px.
                    float stepDip = -(float)Math.Cos(cycle * 2d);
                    if (bone.IsFoot)
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY -= walkingAmount * bone.WalkLiftY * lift;
                    }
                    else if (isBody)
                    {
                        // Transfer center of mass smoothly toward whichever boot is planted, dipping softly on contact.
                        degrees += walkingAmount * (bone.WalkAngle * weightShift);
                        shiftX += walkingAmount * (bone.WalkTravelX * weightShift);
                        shiftY += walkingAmount * (bone.WalkLiftY * stepDip) +
                            walkAnticipation * 0.003f + walkStop * 0.004f + inertiaY * 0.0035f;
                        scaleY -= walkStop * 0.010f;
                        scaleX += walkStop * 0.007f;
                    }
                    else if (isHand)
                    {
                        // Counter-stabilize the hands holding the sunflower book against body bob & lateral shift.
                        degrees += walkingAmount * (bone.WalkAngle * weightShift);
                        shiftX += walkingAmount * (bone.WalkTravelX * weightShift);
                        shiftY += walkingAmount * (bone.WalkLiftY * stepDip);
                    }
                    else if (isHead)
                    {
                        float headPhase = (float)(cycle - 0.35d);
                        degrees += walkingAmount * (bone.WalkAngle * (float)Math.Cos(headPhase));
                        shiftX += walkingAmount * (bone.WalkTravelX * weightShift);
                        shiftY += walkingAmount * (bone.WalkLiftY * stepDip) +
                            walkStop * 0.0025f;
                    }
                    else if (isSkirt)
                    {
                        // Skirt trails weight transfer & forward acceleration without pinching the ankle boot seam.
                        float skirtPhase = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(skirtPhase) -
                            inertiaX * 5.2f - turnImpulse * 4.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(skirtPhase) +
                            inertiaX * 0.0045f;
                        shiftY += walkingAmount * (bone.WalkLiftY * stepDip);
                    }
                    else
                    {
                        // Long hair trails behind head/body with smooth inertia on start, turn, and stop.
                        float hairPhase = (float)(cycle - bone.Phase);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(hairPhase) -
                            inertiaX * 6.5f - turnImpulse * 5.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(hairPhase) +
                            inertiaX * 0.0045f;
                        shiftY -= walkingAmount * bone.WalkLiftY * (float)Math.Cos(hairPhase);
                    }
                }
                else
                {
                    // MilkFrog: clean forward stepping, gentle body waddle and counter-swinging arms.
                    // ViewerGlance is strictly confined to ApplyFrogGlance so body silhouette stays fixed during glance.
                    float stepDip = (float)Math.Cos(cycle * 2d);
                    if (bone.IsFoot)
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY -= walkingAmount * bone.WalkLiftY * lift;
                    }
                    else if (isBody)
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride +
                            inertiaX * 2.5f + turnImpulse * 2.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY += walkingAmount * (bone.WalkLiftY * stepDip) +
                            walkAnticipation * 0.0045f + walkStop * 0.006f + inertiaY * 0.005f;
                        scaleY -= walkAnticipation * 0.012f + walkStop * 0.018f;
                        scaleX += walkAnticipation * 0.010f + walkStop * 0.015f;
                    }
                    else if (isHand)
                    {
                        degrees += walkingAmount * bone.WalkAngle * stride -
                            inertiaX * 4.0f - turnImpulse * 3.0f;
                        shiftX += walkingAmount * bone.WalkTravelX * stride;
                        shiftY -= walkingAmount * bone.WalkLiftY * (float)Math.Cos(cycle + bone.Phase);
                    }
                    else
                    {
                        // Head follows gentle waddle; sweat point maps through this exact Head bone.
                        float headPhase = (float)(cycle - 0.35d);
                        degrees += walkingAmount * bone.WalkAngle * (float)Math.Sin(headPhase) +
                            inertiaX * 1.8f;
                        shiftX += walkingAmount * bone.WalkTravelX * (float)Math.Sin(headPhase);
                        shiftY += walkingAmount * (bone.WalkLiftY * (float)Math.Cos(cycle * 2d - 0.3d)) +
                            walkAnticipation * 0.003f + walkStop * 0.0045f + inertiaY * 0.004f;
                    }
                }

                // Active task / TPS focus motion (blended smoothly).
                if (workingAmount > 0.001f)
                {
                    float work = workingAmount * (float)Math.Sin(workPhase + bone.Phase);
                    degrees += bone.WorkAngle * work;
                    float workShiftY = bone.WorkTravelY * work;
                    if (appearance == PetAppearance.ClaudeGirl && isHand)
                    {
                        // Keep the book calm even while studying attentively.
                        workShiftY *= 0.45f;
                    }
                    shiftY += workShiftY;
                    if (isHead)
                    {
                        // Subtle attentive focus pitch toward forward work area.
                        degrees += workingAmount * forwardSign * 1.1f;
                    }
                }

                // Smooth nervous tension and quota-reset celebration overlays.
                if (nervousBlend > 0.001f)
                {
                    if (isHead)
                        degrees += nervousBlend * (float)Math.Sin(time * 13d) * 0.50f;
                    else if (isBody)
                        shiftX += nervousBlend * (float)Math.Sin(time * 17d) * 0.0014f;
                }
                if (happyFade > 0.001f)
                {
                    float happyWave = (float)Math.Sin(time * 6.4d + bone.Phase);
                    degrees += happyFade * happyWave *
                        (isHead ? 2.1f : isWing ? 4.5f : isTail ? 4.2f : 0.85f);
                    if (isBody)
                    {
                        float happyLift = (float)Math.Sin(time * 6.4d);
                        shiftY -= happyFade * happyLift * happyLift * 0.005f;
                    }
                }

                // Petting contact compression & natural elastic rebound synced with DrawPettingHand.
                if (pettingProgress >= 0f && (petPress > 0.0001f || petRebound > 0.0001f))
                {
                    if (isHead)
                    {
                        shiftY += petPress * 0.015f - petRebound * 0.006f;
                        scaleY += -petPress * 0.032f + petRebound * 0.012f;
                        scaleX += petPress * 0.016f - petRebound * 0.005f;
                        degrees += forwardSign * (petPress * 1.4f - petRebound * 0.6f);
                    }
                    else if (isBody)
                    {
                        shiftY += petPress * 0.0065f - petRebound * 0.0025f;
                        scaleY += -petPress * 0.018f + petRebound * 0.008f;
                        scaleX += petPress * 0.015f - petRebound * 0.005f;
                    }
                    else if (isHat)
                    {
                        shiftY += petPress * 0.013f - petRebound * 0.007f;
                        degrees += name == "Pompom"
                            ? (petPress * 5.0f - petRebound * 3.0f)
                            : (-petPress * 2.5f + petRebound * 1.5f);
                    }
                    else if (isHair || isWing || isTail)
                    {
                        float spread = name == "HairLeft" || name == "LeftWing" ? 1f : -1f;
                        degrees += spread * (petPress * 3.0f - petRebound * 1.5f);
                        shiftY += petPress * 0.005f - petRebound * 0.003f;
                    }
                }

                double angle = degrees * Math.PI / 180d;
                BoneTransform transform = new BoneTransform();
                transform.Cos = (float)Math.Cos(angle);
                transform.Sin = (float)Math.Sin(angle);
                transform.PivotX = bone.PivotX * width;
                transform.PivotY = bone.PivotY * height;
                transform.ShiftX = width * shiftX;
                transform.ShiftY = height * shiftY;
                transform.ScaleX = scaleX;
                transform.ScaleY = scaleY;
                transforms[joint] = transform;
            }

            MapMesh();
            Rasterize();
            BitmapData data = rendered.LockBits(new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                if (data.Stride == width * 4)
                    Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                else
                    for (int y = 0; y < height; y++)
                        Marshal.Copy(pixels, y * width,
                            IntPtr.Add(data.Scan0, y * data.Stride), width);
            }
            finally { rendered.UnlockBits(data); }
            return rendered;
        }

        private void PrepareSurface(int width, int height)
        {
            if (rendered != null) rendered.Dispose();
            this.width = width;
            this.height = height;
            rendered = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            pixels = new int[width * height];
            textureStride = width + 2;
            texture = new int[textureStride * (height + 2)];
            using (Bitmap scaled = new Bitmap(width + 2, height + 2, PixelFormat.Format32bppPArgb))
            {
                using (Graphics graphics = Graphics.FromImage(scaled))
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.Clear(Color.Transparent);
                    graphics.DrawImage(source, new RectangleF(1f + width * Padding,
                        1f + height * Padding, width * ModelScale, height * ModelScale),
                        sourceBounds, GraphicsUnit.Pixel);
                }
                BitmapData data = scaled.LockBits(new Rectangle(Point.Empty, scaled.Size),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    for (int y = 0; y < height + 2; y++)
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride),
                            texture, y * textureStride, textureStride);
                }
                finally { scaled.UnlockBits(data); }
            }
            int left = width, top = height, right = 0, bottom = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if ((uint)texture[(y + 1) * textureStride + x + 1] >> 24 > 100)
                    {
                        left = Math.Min(left, x); top = Math.Min(top, y);
                        right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
                    }
            ArtworkBounds = right > left ? Rectangle.FromLTRB(left, top, right, bottom) :
                new Rectangle(0, 0, width, height);
            for (int x = 0; x <= MeshColumns; x++) columns[x] = width * x / MeshColumns;
            for (int y = 0; y <= MeshRows; y++) rows[y] = height * y / MeshRows;
            PrepareMeshWeights();
            for (int eye = 0; eye < eyes.Length; eye++)
            {
                Eye eyelid = eyes[eye];
                int sampleX = Math.Max(1, Math.Min(width, (int)(eyelid.SkinX * width) + 1));
                int sampleY = Math.Max(1, Math.Min(height, (int)(eyelid.SkinY * height) + 1));
                eyelid.SkinColor = (uint)texture[sampleY * textureStride + sampleX] | 0xff000000u;
                uint red = (eyelid.SkinColor >> 16) & 255;
                uint green = (eyelid.SkinColor >> 8) & 255;
                uint blue = eyelid.SkinColor & 255;
                eyelid.LineColor = 0xff000000u | ((uint)(red * .22f) << 16) |
                    ((uint)(green * .20f) << 8) | (uint)(blue * .22f);
                eyes[eye] = eyelid;
            }
            float eyeLeft = float.MaxValue, eyeTop = float.MaxValue;
            float eyeRight = float.MinValue, eyeBottom = float.MinValue;
            foreach (Eye eye in eyes)
                foreach (PointF point in eye.Outline)
                {
                    eyeLeft = Math.Min(eyeLeft, point.X * width + 1f);
                    eyeTop = Math.Min(eyeTop, point.Y * height + 1f);
                    eyeRight = Math.Max(eyeRight, point.X * width + 1f);
                    eyeBottom = Math.Max(eyeBottom, point.Y * height + 1f);
                }
            eyelidBounds = RectangleF.FromLTRB((float)Math.Floor(eyeLeft), (float)Math.Floor(eyeTop),
                (float)Math.Ceiling(eyeRight), (float)Math.Ceiling(eyeBottom));
        }

        private void MapMesh()
        {
            for (int row = 0; row <= MeshRows; row++)
                for (int column = 0; column <= MeshColumns; column++)
                {
                    int point = row * (MeshColumns + 1) + column;
                    float x = columns[column], y = rows[row];
                    float sourceX = x, sourceY = y;
                    for (int joint = 0; joint < bones.Length; joint++)
                    {
                        float weight = weights[point * bones.Length + joint];
                        if (weight == 0f) continue;
                        BoneTransform transform = transforms[joint];
                        float dx = x - transform.PivotX - transform.ShiftX;
                        float dy = y - transform.PivotY - transform.ShiftY;
                        sourceX += weight * ((transform.Cos * dx + transform.Sin * dy) /
                            transform.ScaleX + transform.PivotX - x);
                        sourceY += weight * ((-transform.Sin * dx + transform.Cos * dy) /
                            transform.ScaleY + transform.PivotY - y);
                    }
                    mappedX[point] = sourceX;
                    mappedY[point] = sourceY;
                }
        }

        private void Rasterize()
        {
            bool drawLids = blink > 0.001f;
            bool turnPupils = isMilkFrog && ViewerGlance > 0.001f;
            for (int row = 0; row < MeshRows; row++)
            {
                int y0 = rows[row], y1 = rows[row + 1];
                if (y0 == y1) continue;
                for (int column = 0; column < MeshColumns; column++)
                {
                    int x0 = columns[column], x1 = columns[column + 1];
                    if (x0 == x1) continue;
                    int upper = row * (MeshColumns + 1) + column;
                    int lower = upper + MeshColumns + 1;
                    for (int y = y0; y < y1; y++)
                    {
                        float vertical = (y - y0) / (float)(y1 - y0);
                        float sx = mappedX[upper] + (mappedX[lower] - mappedX[upper]) * vertical;
                        float sy = mappedY[upper] + (mappedY[lower] - mappedY[upper]) * vertical;
                        float endX = mappedX[upper + 1] + (mappedX[lower + 1] - mappedX[upper + 1]) * vertical;
                        float endY = mappedY[upper + 1] + (mappedY[lower + 1] - mappedY[upper + 1]) * vertical;
                        float stepX = (endX - sx) / (x1 - x0);
                        float stepY = (endY - sy) / (x1 - x0);
                        int target = y * width + x0;
                        for (int x = x0; x < x1; x++)
                        {
                            float sampleX = sx + 1f, sampleY = sy + 1f;
                            int pixel = Sample(sampleX, sampleY);
                            if ((drawLids || turnPupils) && sampleX >= eyelidBounds.Left && sampleX <= eyelidBounds.Right &&
                                sampleY >= eyelidBounds.Top && sampleY <= eyelidBounds.Bottom)
                            {
                                if (turnPupils) pixel = ApplyFrogGlance(sampleX, sampleY, pixel);
                                if (drawLids) pixel = ApplyEyelids(sampleX, sampleY, pixel);
                            }
                            pixels[target++] = pixel;
                            sx += stepX;
                            sy += stepY;
                        }
                    }
                }
            }
        }

        private int ApplyFrogGlance(float x, float y, int original)
        {
            uint alpha = (uint)original >> 24;
            // The PNG is slightly translucent even at the center of the pupil.
            if (alpha < 245) return original;
            float scaleX = width * ModelScale / sourceBounds.Width;
            float scaleY = height * ModelScale / sourceBounds.Height;
            float sourceX = sourceBounds.Left + (x - 1f - width * Padding) / scaleX;
            float sourceY = sourceBounds.Top + (y - 1f - height * Padding) / scaleY;
            float offset;
            if (sourceX < 743f)
            {
                // Turn the near pupil on the rounded eye while pinning the green rim.
                float u = (sourceX - 691.25f) / 36f;
                float v = (sourceY - 138f) / 33f;
                float depthSquared = 1f - u * u - v * v;
                if (depthSquared <= 0f) return original;
                float depth = (float)Math.Sqrt(depthSquared);
                double angle = 0.60d * ViewerGlance * SmoothStep((depth - .12f) / .50f);
                float rotated = (float)(u * Math.Cos(angle) + depth * Math.Sin(angle));
                offset = (rotated - u) * 36f * (1f - SmoothStep((u - .36f) / .52f));
            }
            else
            {
                // The far eye is foreshortened along the right edge of the head.
                float eyeY = sourceY - 139.5f;
                float u = (sourceX - 774.8f - .37f * eyeY) / 5.9f;
                float v = eyeY / 25f;
                float weight = 1f - u * u - v * v;
                if (weight <= 0f) return original;
                offset = 2.6f * ViewerGlance * weight * weight;
            }
            int shifted = Sample(x + offset * scaleX, y);
            uint shiftedAlpha = (uint)shifted >> 24;
            if (shiftedAlpha < 245) return original;
            if (shiftedAlpha == alpha) return shifted;
            // Premultiplied RGB follows the pupil. The head silhouette keeps its alpha.
            uint red = (((uint)shifted >> 16) & 255) * alpha / shiftedAlpha;
            uint green = (((uint)shifted >> 8) & 255) * alpha / shiftedAlpha;
            uint blue = ((uint)shifted & 255) * alpha / shiftedAlpha;
            return (int)((alpha << 24) | (red << 16) | (green << 8) | blue);
        }

        private int ApplyEyelids(float x, float y, int original)
        {
            for (int eye = 0; eye < eyes.Length; eye++)
            {
                Eye eyelid = eyes[eye];
                float centerX = eyelid.X * width + 1f;
                float centerY = eyelid.Y * height + 1f;
                float sourceDx = (x - centerX) * sourceBounds.Width / (width * ModelScale);
                float sourceDy = (y - centerY) * sourceBounds.Height / (height * ModelScale);
                float localX = sourceDx * eyelid.Cos + sourceDy * eyelid.Sin;
                float sourceLocalY = -sourceDx * eyelid.Sin + sourceDy * eyelid.Cos;
                float localY = (-sourceDx * eyelid.Sin + sourceDy * eyelid.Cos) *
                    height * ModelScale / sourceBounds.Height;
                float horizontal = localX / eyelid.SourceHalfWidth;
                float halfHeight = eyelid.HalfHeight * height;
                if (eyelid.Lashes != null)
                {
                    if (localX <= eyelid.Lashes.MinimumU || localX >= eyelid.Lashes.MaximumU ||
                        !ContainsPoint(eyelid.Outline, (x - 1f) / width, (y - 1f) / height)) continue;
                    if (eyelid.ProtectGold)
                    {
                        if (IsGold((uint)original)) continue;
                    }
                    return ApplyTexturedLids(eyelid, localX, sourceLocalY,
                        (x - 1f) / width, (y - 1f) / height, original);
                }
                if (horizontal <= -1f || horizontal >= 1f) continue;
                if (eyelid.Outline != null && !ContainsPoint(eyelid.Outline,
                    (x - 1f) / width, (y - 1f) / height)) continue;
                float arc = (float)Math.Sqrt(1f - horizontal * horizontal);
                float top = -halfHeight * arc;
                float bottom = halfHeight * arc;
                if (localY < top || localY > bottom) continue;
                // Close lids over the unchanged eye texture. Compressing the
                // iris texture also squeezed outlines and the whale's monocle.
                float line = halfHeight * (.05f + .18f * horizontal * horizontal);
                float closure = blink * eyelid.MaximumClosure;
                float upper = top + (line - top) * closure;
                float lower = bottom + (line - bottom) * closure;
                float covered = Math.Max(upper - localY, localY - lower);
                float normalizedY = localY / halfHeight;
                float feather = Math.Max(0f, Math.Min(1f,
                    (1f - horizontal * horizontal - normalizedY * normalizedY) * halfHeight));
                float opacity = Math.Max(0f, Math.Min(1f, covered + .3f)) *
                    Math.Min(1f, closure * 4f) * feather;
                // The frog's eyelid follows the lit eyeball surface rather than
                // turning it into a flat yellow disc.
                float sphere = (float)Math.Sqrt(Math.Max(0f, 1f - horizontal * horizontal - normalizedY * normalizedY));
                uint skin = ShadeColor(eyelid.SkinColor,
                    Math.Max(.68f, .76f + .22f * sphere - .065f * horizontal - .055f * normalizedY));
                int result = BlendPixel(original, skin, opacity);
                float strokeWidth = Math.Max(.45f, halfHeight * .08f);
                float outline = Math.Max(0f, 1f - Math.Min(Math.Abs(localY - upper),
                    Math.Abs(localY - lower)) / strokeWidth) * closure * .9f * feather;
                return BlendPixel(result, eyelid.LineColor, outline);
            }
            return original;
        }

        private int ApplyTexturedLids(Eye eye, float u, float v, float modelX, float modelY, int original)
        {
            LashProfile profile = eye.Lashes;
            float position = (u - profile.MinimumU) / (profile.MaximumU - profile.MinimumU) * (LashProfile.Samples - 1);
            int index = Math.Min(LashProfile.Samples - 2, (int)position);
            float mix = position - index;
            float upper = Lerp(profile.Upper[index], profile.Upper[index + 1], mix);
            float lower = Lerp(profile.Lower[index], profile.Lower[index + 1], mix);
            float upperThickness = Lerp(profile.UpperThickness[index], profile.UpperThickness[index + 1], mix);
            float lowerThickness = Lerp(profile.LowerThickness[index], profile.LowerThickness[index + 1], mix);
            float aa = sourceBounds.Height / (height * ModelScale) * .8f;
            float cornerU0 = eye.CornerU0, cornerU1 = eye.CornerU1;
            float part = Math.Max(0f, Math.Min(1f, (u - cornerU0) / Math.Max(1f, cornerU1 - cornerU0)));
            float closed = Lerp(eye.CornerV0, eye.CornerV1, part) -
                Math.Min(3f, eye.SourceHalfHeight * .10f) * 4f * part * (1f - part);
            float closure = blink;
            float span = profile.MaximumU - profile.MinimumU;
            float spanCoverage = 1f;
#if USAGEPEEK_QA
            float closingRoll = ClosingRollForTesting.HasValue ? ClosingRollForTesting.Value : faceRoll;
#else
            float closingRoll = faceRoll;
#endif
            bool isPhoebe = appearance == PetAppearance.PhoebeChibi;
            bool isClaude = appearance == PetAppearance.ClaudeGirl;
            bool refinedLid = isPhoebe || isClaude;
            bool useFaceRoll = !float.IsNaN(closingRoll);
            float perpScale = 1f;
            if (useFaceRoll)
            {
                double openAngle = Math.Atan2(eye.Sin, eye.Cos);
                double relative = closingRoll * Math.PI / 180d - openAngle;
                float cosRelative = (float)Math.Abs(Math.Cos(relative));
                float normalized = Math.Max(-1f, Math.Min(1f, u / eye.SourceHalfWidth));
                float archHeight = appearance == PetAppearance.PhoebeChibi
                    ? Math.Min(1.7f, eye.SourceHalfHeight * .062f)
                    : Math.Min(3f, eye.SourceHalfHeight * .10f);
                closed = (float)Math.Tan(relative) * u -
                    archHeight * (1f - normalized * normalized);
                span = eye.SourceHalfWidth * (1f - closure * .13f);
                if (refinedLid)
                {
                    span *= Lerp(1f, cosRelative, closure);
                    perpScale = Lerp(1f, cosRelative, closure);
                }
                spanCoverage = refinedLid
                    ? SmoothStep((span - Math.Abs(u)) / Math.Max(2.0f, aa * 2.2f))
                    : Math.Max(0f, Math.Min(1f, (span - Math.Abs(u)) / Math.Max(1f, aa)));
            }
            float newUpper = Lerp(upper, closed, closure);
            float newLower = Lerp(lower, closed, closure);
            float openTopSize = Math.Max(aa * 1.25f, upperThickness * (1f - closure * .55f));
            float topSize = openTopSize;
            if (refinedLid && profile.ClosedThickness > 0f)
            {
                float closeUniform = SmoothStep((closure - 0.30f) / 0.70f);
                float uRatio = Math.Min(1f, Math.Abs(u) / Math.Max(1f, span));
                float endTaper = 1f - 0.30f * uRatio * uRatio;
                float closedSize = Math.Max(aa * 1.25f, profile.ClosedThickness * endTaper);
                topSize = Lerp(openTopSize, closedSize, closeUniform);
            }
            float bottomSize = Math.Max(aa * .6f, lowerThickness * (1f - closure * .65f));
            float topDistance = Math.Abs(v - newUpper) * perpScale;
            float bottomDistance = Math.Abs(v - newLower) * perpScale;
            float topCoverage = Math.Max(0f, Math.Min(1f, (topSize * .5f + aa * .5f - topDistance) / aa));
            float bottomCoverage = Math.Max(0f, Math.Min(1f, (bottomSize * .5f + aa * .5f - bottomDistance) / aa));
            topCoverage *= spanCoverage;
            bottomCoverage *= spanCoverage;
            if (closure >= .95f) bottomCoverage = 0f;
            bool visibleIris = closure < .999f && v > newUpper + topSize * .4f &&
                v < newLower - bottomSize * .4f;
            if (useFaceRoll) visibleIris &= Math.Abs(u) <= span;
            float safeTop = Lerp(profile.SafeTop[index], profile.SafeTop[index + 1], mix);
            float safeBottom = Lerp(profile.SafeBottom[index], profile.SafeBottom[index + 1], mix);
            float edge = Math.Min(Math.Min(v - safeTop, safeBottom - v),
                Math.Min(u - profile.MinimumU, profile.MaximumU - u));
            bool inBaseSafety = ContainsPoint(eye.BaseSafety, modelX, modelY);
            float signedDist = 0f;
            float baseSafeTop = 0f, baseSafeBottom = 0f;
            float outsideFade = 1f;
            if (isPhoebe)
            {
                signedDist = SampleBaseSdf(profile, u, v);
                if (!inBaseSafety)
                {
                    float outsideDist = Math.Max(0f, -signedDist);
                    outsideFade = 1f - SmoothStep((outsideDist - 1.55f) / .35f);
                }
            }
            else if (isClaude)
            {
                baseSafeTop = Lerp(profile.BaseSafeTop[index], profile.BaseSafeTop[index + 1], mix);
                baseSafeBottom = Lerp(profile.BaseSafeBottom[index], profile.BaseSafeBottom[index + 1], mix);
                if (!inBaseSafety)
                {
                    float rimFade = SmoothStep((edge - 1.15f) / 1.45f);
                    float outsideDist = Math.Max(0f, Math.Max(
                        Math.Max(baseSafeTop - v, v - baseSafeBottom),
                        Math.Max(profile.BaseMinimumU - u, u - profile.BaseMaximumU)));
                    outsideFade = Math.Min(rimFade, 1f - SmoothStep((outsideDist - .35f) / 1.35f));
                }
            }
            int result = original;
            if (!visibleIris)
            {
                uint skin = SampleSkin(profile, u, v);
                uint alpha = (uint)original >> 24;
                float red = alpha > 0 ? (((uint)original >> 16) & 255) * 255f / alpha : 0f;
                float green = alpha > 0 ? (((uint)original >> 8) & 255) * 255f / alpha : 0f;
                float blue = alpha > 0 ? ((uint)original & 255) * 255f / alpha : 0f;
                bool opening = ContainsPoint(eye.Opening, modelX, modelY);
                float coverage;
                if (refinedLid)
                {
                    float skinR = (skin >> 16) & 255, skinG = (skin >> 8) & 255, skinB = skin & 255;
                    float skinLum = (skinR + skinG * 2f + skinB) * .25f;
                    float origLum = (red + green * 2f + blue) * .25f;
                    if (opening)
                    {
                        coverage = 1f;
                    }
                    else if (isPhoebe)
                    {
                        if (inBaseSafety)
                        {
                            float darkMask = Math.Max(
                                SmoothStep((skinR - red - 6f) / 14f),
                                SmoothStep((skinLum - origLum - 12f) / 20f));
                            float purpleMask = SmoothStep((blue - green - 5f) / 12f) *
                                SmoothStep((blue - red + 8f) / 14f);
                            float chroma = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                            float scleraMask = SmoothStep((origLum - 242f) / 8f) * (1f - SmoothStep((chroma - 6f) / 8f));
                            float pigmentStrength = Math.Max(darkMask, Math.Max(purpleMask, scleraMask));
                            float baseFeather = SmoothStep(Math.Max(0f, signedDist) / 5.0f);
                            coverage = Math.Max(baseFeather, pigmentStrength);
                        }
                        else
                        {
                            float outsideDark = SmoothStep((skinR - red - 9f) / 15f) * SmoothStep((234f - red) / 18f);
                            float outsidePurple = SmoothStep((blue - green - 8f) / 14f) *
                                SmoothStep((blue - red + 6f) / 14f);
                            coverage = Math.Max(outsideDark, outsidePurple) * outsideFade;
                        }
                    }
                    else
                    {
                        if (inBaseSafety)
                        {
                            float darkMask = SmoothStep((skinLum - origLum - 12f) / 22f);
                            float chroma = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                            float scleraMask = SmoothStep((origLum - 242f) / 8f) * (1f - SmoothStep((chroma - 6f) / 8f));
                            float pigmentStrength = Math.Max(darkMask, scleraMask);
                            float baseEdge = Math.Min(Math.Min(v - baseSafeTop, baseSafeBottom - v),
                                Math.Min(u - profile.BaseMinimumU, profile.BaseMaximumU - u));
                            float baseFeather = SmoothStep(baseEdge / 5.5f);
                            coverage = Math.Max(baseFeather, pigmentStrength);
                        }
                        else
                        {
                            float outsideDark = SmoothStep((212f - origLum) / 28f) * SmoothStep((skinLum - origLum - 22f) / 20f);
                            coverage = outsideDark * outsideFade;
                        }
                    }
                }
                else
                {
                    float feather = Math.Max(0f, Math.Min(1f, edge / 4f));
                    bool pigment = opening || (red < 230f && (red + green * 2f + blue) < 720f) ||
                        (red > 245f && green > 245f && blue > 245f) ||
                        (eye.PurpleFringe && blue > green + 15f && blue > red);
                    coverage = pigment ? 1f : feather;
                    if (!pigment && !inBaseSafety) coverage = 0f;
                }
                result = BlendPixel(result, skin, coverage * Math.Min(1f, closure * 12f));
            }
            if (topCoverage > 0f)
            {
                if (refinedLid && !inBaseSafety) topCoverage *= outsideFade;
                if (topCoverage > 0f)
                {
                    float vertical = Math.Max(0f, Math.Min(1f, (v - newUpper) * perpScale / topSize + .5f));
                    uint color = SampleLash(profile.UpperTexture, index, mix, vertical);
                    float cR = (color >> 16) & 255, cG = (color >> 8) & 255, cB = color & 255;
                    float light = (cR + cG * 2f + cB) * .25f;
                    if (refinedLid && closure > .55f)
                    {
                        float unify = SmoothStep((closure - .55f) / .45f);
                        float paleMix = SmoothStep((light - 45f) / 45f);
                        if (eye.PurpleFringe)
                            paleMix = Math.Max(paleMix, SmoothStep((cB - cG - 6f) / 14f));
                        color = MixColor(color, eye.LineColor, unify * Math.Max(.72f, paleMix));
                    }
                    else if (closure > .85f && light > 90f)
                    {
                        color = MixColor(color, eye.LineColor, Math.Min(1f, (closure - .85f) / .15f));
                    }
                    result = BlendPixel(result, color, topCoverage);
                }
            }
            if (bottomCoverage > 0f && topCoverage < 1f)
            {
                if (refinedLid && !inBaseSafety) bottomCoverage *= outsideFade;
                if (bottomCoverage > 0f)
                {
                    float vertical = Math.Max(0f, Math.Min(1f, (v - newLower) * perpScale / bottomSize + .5f));
                    uint color = SampleLash(profile.LowerTexture, index, mix, vertical);
                    result = BlendPixel(result, color, bottomCoverage * (1f - topCoverage));
                }
            }
            return result;
        }

        private static float Lerp(float a, float b, float amount) { return a + (b - a) * amount; }

        private static float SmoothStep(float amount)
        {
            amount = Math.Max(0f, Math.Min(1f, amount));
            return amount * amount * (3f - 2f * amount);
        }

        private static uint ShadeColor(uint color, float brightness)
        {
            return 0xff000000u | ((uint)Math.Min(255f, ((color >> 16) & 255) * brightness) << 16) |
                ((uint)Math.Min(255f, ((color >> 8) & 255) * brightness) << 8) |
                (uint)Math.Min(255f, (color & 255) * brightness);
        }

        private static uint SampleSkin(LashProfile profile, float u, float v)
        {
            float x = Math.Max(0f, Math.Min(LashProfile.SkinSize - 1.001f,
                (u - profile.MinimumU) / (profile.MaximumU - profile.MinimumU) * (LashProfile.SkinSize - 1)));
            float y = Math.Max(0f, Math.Min(LashProfile.SkinSize - 1.001f,
                (v - profile.MinimumV) / Math.Max(1f, profile.MaximumV - profile.MinimumV) * (LashProfile.SkinSize - 1)));
            int ix = (int)x, iy = (int)y;
            int point = iy * LashProfile.SkinSize + ix;
            uint a = MixColor(profile.SkinTexture[point], profile.SkinTexture[point + 1], x - ix);
            uint b = MixColor(profile.SkinTexture[point + LashProfile.SkinSize],
                profile.SkinTexture[point + LashProfile.SkinSize + 1], x - ix);
            return MixColor(a, b, y - iy);
        }

        private static float SampleBaseSdf(LashProfile profile, float u, float v)
        {
            float x = Math.Max(0f, Math.Min(LashProfile.SdfSize - 1.001f,
                (u - profile.MinimumU) / (profile.MaximumU - profile.MinimumU) * (LashProfile.SdfSize - 1)));
            float y = Math.Max(0f, Math.Min(LashProfile.SdfSize - 1.001f,
                (v - profile.MinimumV) / Math.Max(1f, profile.MaximumV - profile.MinimumV) * (LashProfile.SdfSize - 1)));
            int ix = (int)x, iy = (int)y;
            int point = iy * LashProfile.SdfSize + ix;
            float a = Lerp(profile.BaseSdf[point], profile.BaseSdf[point + 1], x - ix);
            float b = Lerp(profile.BaseSdf[point + LashProfile.SdfSize],
                profile.BaseSdf[point + LashProfile.SdfSize + 1], x - ix);
            return Lerp(a, b, y - iy);
        }

        private void PrepareLashProfiles()
        {
            Rectangle bounds = Rectangle.Empty;
            foreach (Eye eye in eyes)
            {
                if (eye.SourceLashOutline == null) continue;
                foreach (PointF point in eye.SourceLashOutline)
                {
                    Rectangle pixel = new Rectangle((int)point.X, (int)point.Y, 1, 1);
                    bounds = bounds.IsEmpty ? pixel : Rectangle.Union(bounds, pixel);
                }
            }
            if (bounds.IsEmpty) return;
            foreach (Eye eye in eyes)
            {
                PointF point = new PointF(sourceBounds.X + (eye.SkinX - Padding) / ModelScale * sourceBounds.Width,
                    sourceBounds.Y + (eye.SkinY - Padding) / ModelScale * sourceBounds.Height);
                bounds = Rectangle.Union(bounds, new Rectangle((int)point.X, (int)point.Y, 1, 1));
            }
            bounds.Inflate(20, 20);
            bounds.Intersect(new Rectangle(Point.Empty, source.Size));
            int[] original = new int[bounds.Width * bounds.Height];
            BitmapData data = source.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < bounds.Height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), original, y * bounds.Width, bounds.Width);
            }
            finally { source.UnlockBits(data); }

            for (int index = 0; index < eyes.Length; index++)
            {
                Eye eye = eyes[index];
                if (eye.SourceLashOutline == null) continue;
                PointF[] polygon = new PointF[eye.SourceLashOutline.Length];
                PointF[] basePolygon = new PointF[eye.BaseSafety.Length];
                PointF[] openingPolygon = new PointF[eye.Opening.Length];
                float openingMinimumU = float.MaxValue, openingMaximumU = float.MinValue;
                for (int point = 0; point < openingPolygon.Length; point++)
                {
                    PointF value = new PointF(sourceBounds.X + (eye.Opening[point].X - Padding) / ModelScale * sourceBounds.Width,
                        sourceBounds.Y + (eye.Opening[point].Y - Padding) / ModelScale * sourceBounds.Height);
                    float dx = value.X - eye.SourceX, dy = value.Y - eye.SourceY;
                    openingPolygon[point] = new PointF(dx * eye.Cos + dy * eye.Sin, -dx * eye.Sin + dy * eye.Cos);
                    openingMinimumU = Math.Min(openingMinimumU, openingPolygon[point].X);
                    openingMaximumU = Math.Max(openingMaximumU, openingPolygon[point].X);
                }
                float baseMinimum = float.MaxValue, baseMaximum = float.MinValue;
                for (int point = 0; point < basePolygon.Length; point++)
                {
                    PointF value = new PointF(sourceBounds.X + (eye.BaseSafety[point].X - Padding) / ModelScale * sourceBounds.Width,
                        sourceBounds.Y + (eye.BaseSafety[point].Y - Padding) / ModelScale * sourceBounds.Height);
                    float dx = value.X - eye.SourceX, dy = value.Y - eye.SourceY;
                    basePolygon[point] = new PointF(dx * eye.Cos + dy * eye.Sin, -dx * eye.Sin + dy * eye.Cos);
                    baseMinimum = Math.Min(baseMinimum, basePolygon[point].X);
                    baseMaximum = Math.Max(baseMaximum, basePolygon[point].X);
                }
                float minimum = float.MaxValue, maximum = float.MinValue;
                for (int point = 0; point < polygon.Length; point++)
                {
                    PointF value = eye.SourceLashOutline[point];
                    float dx = value.X - eye.SourceX, dy = value.Y - eye.SourceY;
                    polygon[point] = new PointF(dx * eye.Cos + dy * eye.Sin, -dx * eye.Sin + dy * eye.Cos);
                    minimum = Math.Min(minimum, polygon[point].X);
                    maximum = Math.Max(maximum, polygon[point].X);
                }
                LashProfile profile = new LashProfile();
                profile.MinimumU = minimum;
                profile.MaximumU = maximum;
                profile.BaseMinimumU = baseMinimum;
                profile.BaseMaximumU = baseMaximum;
                profile.MinimumV = float.MaxValue;
                profile.MaximumV = float.MinValue;
                foreach (PointF point in polygon)
                {
                    profile.MinimumV = Math.Min(profile.MinimumV, point.Y);
                    profile.MaximumV = Math.Max(profile.MaximumV, point.Y);
                }
                float maximumThickness = Math.Max(2f, eye.SourceHalfHeight * .22f);
                for (int column = 0; column < LashProfile.Samples; column++)
                {
                    float u = Lerp(minimum + .001f, maximum - .001f, column / (float)(LashProfile.Samples - 1));
                    float top = float.MaxValue, bottom = float.MinValue;
                    for (int point = 0, previous = polygon.Length - 1; point < polygon.Length; previous = point++)
                    {
                        PointF a = polygon[point], b = polygon[previous];
                        if ((a.X > u) == (b.X > u)) continue;
                        float v = a.Y + (b.Y - a.Y) * (u - a.X) / (b.X - a.X);
                        top = Math.Min(top, v);
                        bottom = Math.Max(bottom, v);
                    }
                    if (top == float.MaxValue || bottom <= top) top = bottom = 0f;
                    profile.SafeTop[column] = top;
                    profile.SafeBottom[column] = bottom;
                    float baseU = Math.Max(baseMinimum + .01f, Math.Min(baseMaximum - .01f, u));
                    float baseTop = float.MaxValue, baseBottom = float.MinValue;
                    for (int point = 0, previous = basePolygon.Length - 1; point < basePolygon.Length; previous = point++)
                    {
                        PointF a = basePolygon[point], b = basePolygon[previous];
                        if ((a.X > baseU) == (b.X > baseU)) continue;
                        float v = a.Y + (b.Y - a.Y) * (baseU - a.X) / (b.X - a.X);
                        baseTop = Math.Min(baseTop, v);
                        baseBottom = Math.Max(baseBottom, v);
                    }
                    if (baseTop == float.MaxValue || baseBottom <= baseTop) { baseTop = top; baseBottom = bottom; }
                    profile.BaseSafeTop[column] = baseTop;
                    profile.BaseSafeBottom[column] = baseBottom;
                    float openingU = Math.Max(openingMinimumU + .01f, Math.Min(openingMaximumU - .01f, u));
                    float openingTop = float.MaxValue, openingBottom = float.MinValue;
                    for (int point = 0, previous = openingPolygon.Length - 1; point < openingPolygon.Length; previous = point++)
                    {
                        PointF a = openingPolygon[point], b = openingPolygon[previous];
                        if ((a.X > openingU) == (b.X > openingU)) continue;
                        float v = a.Y + (b.Y - a.Y) * (openingU - a.X) / (b.X - a.X);
                        openingTop = Math.Min(openingTop, v);
                        openingBottom = Math.Max(openingBottom, v);
                    }
                    if (openingTop == float.MaxValue || openingBottom <= openingTop)
                    { openingTop = top; openingBottom = bottom; }
                    float middle = (openingTop + openingBottom) * .5f;
                    float upperStart = top, lowerEnd = bottom;
                    bool foundUpper = false;
                    for (float v = Math.Max(top, openingTop - maximumThickness * .9f); v <= Math.Min(middle, openingTop + 3f); v += .5f)
                        if (IsLash(OriginalEyePixel(original, bounds, eye, u, v)))
                        { upperStart = v; foundUpper = true; break; }
                    lowerEnd = openingBottom + 1.25f;
                    float upperThickness = 1f, lowerThickness = 2f;
                    if (foundUpper)
                        while (upperThickness < maximumThickness &&
                            IsLash(OriginalEyePixel(original, bounds, eye, u, upperStart + upperThickness)))
                            upperThickness += .5f;
                    profile.Upper[column] = upperStart + upperThickness * .5f;
                    profile.Lower[column] = lowerEnd - lowerThickness * .5f;
                    profile.UpperThickness[column] = upperThickness;
                    profile.LowerThickness[column] = lowerThickness;
                    for (int row = 0; row < LashProfile.TextureRows; row++)
                    {
                        float part = row / (float)(LashProfile.TextureRows - 1);
                        profile.UpperTexture[column * LashProfile.TextureRows + row] =
                            OriginalEyePixel(original, bounds, eye, u, upperStart + Math.Max(.25f, upperThickness - .75f) * part) | 0xff000000u;
                        profile.LowerTexture[column * LashProfile.TextureRows + row] =
                            OriginalEyePixel(original, bounds, eye, u, lowerEnd - lowerThickness + Math.Max(.25f, lowerThickness - .75f) * part) | 0xff000000u;
                    }
                }
                SmoothProfile(profile);
                if (appearance == PetAppearance.PhoebeChibi || appearance == PetAppearance.ClaudeGirl)
                {
                    float sumThickness = 0f;
                    int centerStart = LashProfile.Samples / 4;
                    int centerEnd = LashProfile.Samples * 3 / 4;
                    for (int col = centerStart; col < centerEnd; col++)
                        sumThickness += profile.UpperThickness[col];
                    float average = sumThickness / Math.Max(1, centerEnd - centerStart);
                    profile.ClosedThickness = appearance == PetAppearance.PhoebeChibi
                        ? Math.Max(2.3f, Math.Min(3.4f, average * .50f))
                        : Math.Max(2.6f, Math.Min(4.2f, average * .48f));
                    if (appearance == PetAppearance.PhoebeChibi)
                    {
                        profile.BaseSdf = new float[LashProfile.SdfSize * LashProfile.SdfSize];
                        for (int sy = 0; sy < LashProfile.SdfSize; sy++)
                        {
                            float sv = Lerp(profile.MinimumV, profile.MaximumV, sy / (float)(LashProfile.SdfSize - 1));
                            for (int sx = 0; sx < LashProfile.SdfSize; sx++)
                            {
                                float su = Lerp(profile.MinimumU, profile.MaximumU, sx / (float)(LashProfile.SdfSize - 1));
                                float minDistSq = float.MaxValue;
                                for (int point = 0, previous = basePolygon.Length - 1; point < basePolygon.Length; previous = point++)
                                {
                                    PointF a = basePolygon[previous], b = basePolygon[point];
                                    float dx = b.X - a.X, dy = b.Y - a.Y;
                                    float lenSq = dx * dx + dy * dy;
                                    float t = lenSq > 0f ? Math.Max(0f, Math.Min(1f, ((su - a.X) * dx + (sv - a.Y) * dy) / lenSq)) : 0f;
                                    float ex = su - a.X - t * dx, ey = sv - a.Y - t * dy;
                                    float d2 = ex * ex + ey * ey;
                                    if (d2 < minDistSq) minDistSq = d2;
                                }
                                float dist = (float)Math.Sqrt(minDistSq);
                                profile.BaseSdf[sy * LashProfile.SdfSize + sx] = ContainsPoint(basePolygon, su, sv) ? dist : -dist;
                            }
                        }
                    }
                }
                PrepareSkinTexture(profile, eye, original, bounds);
                eye.Lashes = profile;
                eyes[index] = eye;
            }
        }

        private void PrepareSkinTexture(LashProfile profile, Eye eye, int[] original, Rectangle bounds)
        {
            float skinX = sourceBounds.X + (eye.SkinX - Padding) / ModelScale * sourceBounds.Width;
            float skinY = sourceBounds.Y + (eye.SkinY - Padding) / ModelScale * sourceBounds.Height;
            int seedX = Math.Max(0, Math.Min(bounds.Width - 1, (int)Math.Round(skinX) - bounds.X));
            int seedY = Math.Max(0, Math.Min(bounds.Height - 1, (int)Math.Round(skinY) - bounds.Y));
            uint seed = (uint)original[seedY * bounds.Width + seedX] | 0xff000000u;
            float seedR = (seed >> 16) & 255, seedG = (seed >> 8) & 255, seedB = seed & 255;
            List<SkinAnchor> anchors = new List<SkinAnchor>();
            Rectangle eyeBounds = Rectangle.Empty;
            foreach (PointF point in eye.SourceLashOutline)
            {
                Rectangle pixel = new Rectangle((int)point.X, (int)point.Y, 1, 1);
                eyeBounds = eyeBounds.IsEmpty ? pixel : Rectangle.Union(eyeBounds, pixel);
            }
            bool isPhoebe = appearance == PetAppearance.PhoebeChibi;
            bool isClaude = appearance == PetAppearance.ClaudeGirl;
            int inflate = isPhoebe ? 10 : isClaude ? 13 : 16;
            int step = isPhoebe || isClaude ? 2 : 3;
            float maxDiffSq = isPhoebe ? 72f * 72f : isClaude ? 68f * 68f : 80f * 80f;
            float maxGbDelta = isClaude ? 11f : 7f;
            float minGbDelta = isPhoebe ? -22f : -20f;
            eyeBounds.Inflate(inflate, inflate);
            eyeBounds.Intersect(bounds);
            for (int y = eyeBounds.Top; y < eyeBounds.Bottom; y += step)
                for (int x = eyeBounds.Left; x < eyeBounds.Right; x += step)
                {
                    if (ContainsPoint(eye.SourceLashOutline, x, y)) continue;
                    uint color = (uint)original[(y - bounds.Y) * bounds.Width + x - bounds.X];
                    if ((color >> 24) < 180) continue;
                    float red = (color >> 16) & 255, green = (color >> 8) & 255, blue = color & 255;
                    float difference = (red - seedR) * (red - seedR) +
                        (green - seedG) * (green - seedG) + (blue - seedB) * (blue - seedB);
                    if (difference > maxDiffSq || red < green * .95f || red < blue * .93f ||
                        (green - blue) - (seedG - seedB) > maxGbDelta ||
                        (green - blue) - (seedG - seedB) < minGbDelta) continue;
                    float dx = x - eye.SourceX, dy = y - eye.SourceY;
                    anchors.Add(new SkinAnchor { U = dx * eye.Cos + dy * eye.Sin,
                        V = -dx * eye.Sin + dy * eye.Cos, R = red, G = green, B = blue });
                }
            float localChromaMix = isPhoebe ? .96f : isClaude ? .92f : .70f;
            for (int y = 0; y < LashProfile.SkinSize; y++)
                for (int x = 0; x < LashProfile.SkinSize; x++)
                {
                    float u = Lerp(profile.MinimumU, profile.MaximumU, x / (float)(LashProfile.SkinSize - 1));
                    float v = Lerp(profile.MinimumV, profile.MaximumV, y / (float)(LashProfile.SkinSize - 1));
                    float total = isPhoebe ? 1e-8f : .0002f;
                    float red = seedR * total, green = seedG * total, blue = seedB * total;
                    foreach (SkinAnchor anchor in anchors)
                    {
                        float du = u - anchor.U, dv = v - anchor.V;
                        float dist2 = du * du + dv * dv;
                        float weight = isPhoebe
                            ? 1f / (dist2 * (float)Math.Sqrt(dist2) + 80f)
                            : isClaude
                                ? 1f / (dist2 * dist2 + 120f)
                                : 1f / (dist2 + 25f);
                        red += anchor.R * weight; green += anchor.G * weight; blue += anchor.B * weight;
                        total += weight;
                    }
                    red /= total; green /= total; blue /= total;
                    float brightness = (red + green * 2f + blue) /
                        Math.Max(1f, seedR + seedG * 2f + seedB);
                    red = Lerp(Math.Min(255f, seedR * brightness), red, localChromaMix);
                    green = Lerp(Math.Min(255f, seedG * brightness), green, localChromaMix);
                    blue = Lerp(Math.Min(255f, seedB * brightness), blue, localChromaMix);
                    profile.SkinTexture[y * LashProfile.SkinSize + x] = 0xff000000u |
                        ((uint)red << 16) | ((uint)green << 8) | (uint)blue;
                }
        }

        private static void SmoothProfile(LashProfile profile)
        {
            float[] temporary = new float[LashProfile.Samples];
            foreach (float[] values in new[] { profile.Upper, profile.Lower,
                profile.UpperThickness, profile.LowerThickness })
                for (int pass = 0; pass < 2; pass++)
                {
                    Array.Copy(values, temporary, values.Length);
                    for (int column = 1; column < values.Length - 1; column++)
                        values[column] = (temporary[column - 1] + temporary[column] * 2f + temporary[column + 1]) * .25f;
                }
        }

        private static uint OriginalEyePixel(int[] pixels, Rectangle bounds, Eye eye, float u, float v)
        {
            int x = (int)Math.Round(eye.SourceX + eye.Cos * u - eye.Sin * v) - bounds.X;
            int y = (int)Math.Round(eye.SourceY + eye.Sin * u + eye.Cos * v) - bounds.Y;
            if (x < 0 || y < 0 || x >= bounds.Width || y >= bounds.Height) return 0;
            return (uint)pixels[y * bounds.Width + x];
        }

        private static uint SampleLash(uint[] strip, int column, float horizontal, float vertical)
        {
            float row = vertical * (LashProfile.TextureRows - 1);
            int y = Math.Min(LashProfile.TextureRows - 2, (int)row);
            uint upper = MixColor(strip[column * LashProfile.TextureRows + y],
                strip[(column + 1) * LashProfile.TextureRows + y], horizontal);
            uint lower = MixColor(strip[column * LashProfile.TextureRows + y + 1],
                strip[(column + 1) * LashProfile.TextureRows + y + 1], horizontal);
            return MixColor(upper, lower, row - y);
        }

        private static uint MixColor(uint a, uint b, float amount)
        {
            return 0xff000000u |
                ((uint)Lerp((a >> 16) & 255, (b >> 16) & 255, amount) << 16) |
                ((uint)Lerp((a >> 8) & 255, (b >> 8) & 255, amount) << 8) |
                (uint)Lerp(a & 255, b & 255, amount);
        }

        private static bool IsLash(uint color)
        {
            uint red = (color >> 16) & 255, green = (color >> 8) & 255, blue = color & 255;
            return (color >> 24) > 100 && red < 175 && (red + green * 2 + blue) < 360;
        }

        private static bool IsGold(uint color)
        {
            uint red = (color >> 16) & 255, green = (color >> 8) & 255, blue = color & 255;
            return red > 80 && green > 45 && red > green * 1.25f &&
                green > blue * 1.55f && red > blue * 2f;
        }

        private static bool ContainsPoint(PointF[] polygon, float x, float y)
        {
            bool inside = false;
            for (int index = 0, previous = polygon.Length - 1; index < polygon.Length; previous = index++)
            {
                PointF a = polygon[index], b = polygon[previous];
                if ((a.Y > y) != (b.Y > y) && x <
                    (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            return inside;
        }

        private static int BlendPixel(int original, uint color, float opacity)
        {
            uint alpha = (uint)original >> 24;
            if (alpha == 0 || opacity <= 0f) return original;
            uint amount = (uint)(Math.Min(1f, opacity) * 256f);
            uint red = (((color >> 16) & 255) * alpha / 255) << 16;
            uint green = (((color >> 8) & 255) * alpha / 255) << 8;
            uint blue = (color & 255) * alpha / 255;
            uint target = (alpha << 24) | red | green | blue;
            const uint channels = 0x00ff00ff;
            uint mixedRb = ((((uint)original & channels) * (256 - amount) +
                (target & channels) * amount) >> 8) & channels;
            uint mixedAg = (((((uint)original >> 8) & channels) * (256 - amount) +
                ((target >> 8) & channels) * amount) >> 8) & channels;
            return (int)(mixedRb | (mixedAg << 8));
        }

        private int Sample(float x, float y)
        {
            if (x < 0f || y < 0f || x >= width + 1f || y >= height + 1f) return 0;
            int ix = (int)x, iy = (int)y;
            uint fx = (uint)((x - ix) * 256f), fy = (uint)((y - iy) * 256f);
            int point = iy * textureStride + ix;
            uint a = (uint)texture[point], b = (uint)texture[point + 1];
            uint c = (uint)texture[point + textureStride], d = (uint)texture[point + textureStride + 1];
            const uint channels = 0x00ff00ff;
            uint upperRb = (((a & channels) * (256 - fx) + (b & channels) * fx) >> 8) & channels;
            uint lowerRb = (((c & channels) * (256 - fx) + (d & channels) * fx) >> 8) & channels;
            uint upperAg = ((((a >> 8) & channels) * (256 - fx) + ((b >> 8) & channels) * fx) >> 8) & channels;
            uint lowerAg = ((((c >> 8) & channels) * (256 - fx) + ((d >> 8) & channels) * fx) >> 8) & channels;
            uint rb = ((upperRb * (256 - fy) + lowerRb * fy) >> 8) & channels;
            uint ag = ((upperAg * (256 - fy) + lowerAg * fy) >> 8) & channels;
            return (int)(rb | (ag << 8));
        }

        // Coordinates describe joints on the original, uncropped PNG. They are
        // converted once to the caller's selected crop and padded model canvas.
        private Bone BoneAt(string name, float pivotX, float pivotY,
            float centerX, float centerY, float radiusX, float radiusY,
            float idleAngle, float walkAngle, float phase,
            float travelX, float liftY, bool foot)
        {
            Bone bone = new Bone();
            bone.Name = name;
            bone.PivotX = ModelX(pivotX); bone.PivotY = ModelY(pivotY);
            bone.CenterX = ModelX(centerX); bone.CenterY = ModelY(centerY);
            bone.RadiusX = radiusX * source.Width / sourceBounds.Width * ModelScale;
            bone.RadiusY = radiusY * source.Height / sourceBounds.Height * ModelScale;
            bone.IdleAngle = idleAngle; bone.WalkAngle = walkAngle; bone.Phase = phase;
            bone.WalkTravelX = travelX * ModelScale;
            bone.WalkLiftY = liftY * ModelScale;
            bone.IsFoot = foot;
            return bone;
        }

        private float ModelX(float x) { return Padding + (x * source.Width - sourceBounds.X) / sourceBounds.Width * ModelScale; }
        private float ModelY(float y) { return Padding + (y * source.Height - sourceBounds.Y) / sourceBounds.Height * ModelScale; }

        private Bone[] CreateBones(PetAppearance appearance)
        {
            Bone head, body;
            Bone[] result;
            float opposite = (float)Math.PI;
            switch (appearance)
            {
                case PetAppearance.MilkFrog:
                    head = BoneAt("Head", .54f, .25f, .55f, .15f, .20f, .22f, 1.0f, 1.8f, 1.0f, .0025f, .004f, false);
                    body = BoneAt("Body", .50f, .72f, .50f, .53f, .34f, .33f, .4f, 2.6f, opposite, .005f, .0055f, false);
                    result = new[] { head, body,
                        BoneAt("LeftFoot", .42f, .76f, .42f, .91f, .105f, .20f, .3f, -2.8f, 0f, .0042f, .0135f, true),
                        BoneAt("RightFoot", .61f, .76f, .64f, .88f, .12f, .19f, .3f, -2.8f, opposite, .0042f, .0135f, true),
                        BoneAt("LeftHand", .35f, .38f, .49f, .47f, .18f, .12f, .7f, 5.8f, opposite, .007f, .005f, false),
                        BoneAt("RightHand", .68f, .39f, .72f, .46f, .09f, .13f, .7f, 5.8f, 0f, .007f, .005f, false) };
                    break;
                case PetAppearance.ClaudeGirl:
                    head = BoneAt("Head", .49f, .35f, .50f, .21f, .24f, .24f, 1.1f, -0.75f, .8f, .0015f, .0025f, false);
                    body = BoneAt("Body", .51f, .62f, .51f, .49f, .23f, .23f, .3f, 1.35f, opposite, .0042f, .0042f, false);
                    result = new[] { head, body,
                        BoneAt("LeftFoot", .47f, .89f, .465f, .925f, .065f, .10f, .2f, 3.0f, 0f, -.0036f, .0068f, true),
                        BoneAt("RightFoot", .54f, .89f, .54f, .94f, .065f, .10f, .2f, 3.0f, opposite, -.0036f, .0068f, true),
                        BoneAt("Skirt", .51f, .59f, .51f, .79f, .36f, .22f, .65f, 3.2f, .45f, .0045f, .0030f, false),
                        BoneAt("HairLeft", .39f, .27f, .26f, .55f, .16f, .28f, 2.0f, 4.6f, .95f, .005f, .0035f, false),
                        BoneAt("HairRight", .60f, .25f, .77f, .59f, .16f, .28f, 2.0f, 4.6f, 1.30f, .005f, .0035f, false),
                        BoneAt("LeftHand", .39f, .40f, .42f, .47f, .10f, .13f, .25f, -0.65f, 2.0f, -.0020f, -.0024f, false),
                        BoneAt("RightHand", .58f, .38f, .56f, .49f, .10f, .12f, .25f, -0.65f, 2.0f, -.0020f, -.0024f, false) };
                    break;
                case PetAppearance.ChatGptGirl:
                    head = BoneAt("Head", .49f, .44f, .48f, .28f, .24f, .29f, 1.3f, 2.0f, .8f, .003f, .005f, false);
                    body = BoneAt("Body", .51f, .80f, .51f, .64f, .34f, .29f, .55f, 2.0f, 0f, .006f, .012f, false);
                    result = new[] { head, body,
                        BoneAt("LeftWing", .29f, .47f, .17f, .57f, .20f, .22f, 2.2f, -11.5f, 0f, .008f, .006f, false),
                        BoneAt("RightWing", .74f, .43f, .84f, .57f, .19f, .23f, -2.2f, 11.5f, 0f, .008f, .006f, false),
                        BoneAt("Tail", .79f, .70f, .70f, .86f, .25f, .18f, 2.4f, 9.0f, 1.45f, .010f, .009f, false),
                        BoneAt("HairLeft", .37f, .34f, .19f, .68f, .16f, .27f, 1.9f, 4.2f, 1.05f, .004f, .004f, false),
                        BoneAt("HairRight", .64f, .36f, .80f, .71f, .15f, .27f, 1.9f, 4.6f, 1.45f, .004f, .004f, false),
                        BoneAt("LeftHand", .47f, .55f, .44f, .46f, .10f, .15f, .6f, 2.0f, opposite, .003f, .004f, false) };
                    break;
                case PetAppearance.PhoebeChibi:
                    head = BoneAt("Head", .48f, .73f, .49f, .59f, .29f, .25f, 1.1f, 2.0f, .9f, .003f, .0035f, false);
                    body = BoneAt("Body", .50f, .95f, .50f, .84f, .23f, .15f, .55f, 2.6f, opposite, .0065f, .010f, false);
                    result = new[] { head, body,
                        BoneAt("LeftFoot", .43f, .87f, .405f, .935f, .09f, .07f, .4f, -4.2f, 0f, .0055f, .0085f, true),
                        BoneAt("RightFoot", .56f, .87f, .555f, .94f, .09f, .07f, .4f, -4.2f, opposite, .0055f, .0085f, true),
                        BoneAt("Hat", .47f, .45f, .41f, .36f, .29f, .15f, 1.7f, 4.6f, 1.2f, .004f, .004f, false),
                        BoneAt("Pompom", .26f, .51f, .11f, .81f, .14f, .25f, 2.2f, 7.5f, 2.05f, .008f, .006f, false),
                        BoneAt("HairLeft", .37f, .65f, .28f, .83f, .13f, .17f, 1.5f, 4.0f, 1.15f, .003f, .004f, false),
                        BoneAt("HairRight", .62f, .65f, .67f, .83f, .13f, .17f, 1.5f, 4.0f, 1.85f, .003f, .004f, false) };
                    break;
                default:
                    head = BoneAt("Head", .40f, .58f, .39f, .36f, .30f, .35f, 1.0f, 1.6f, .7f, .004f, .005f, false);
                    body = BoneAt("Body", .57f, .81f, .58f, .73f, .38f, .27f, .45f, 2.1f, opposite, .008f, .007f, false);
                    result = new[] { head, body,
                        BoneAt("LeftHand", .26f, .72f, .28f, .60f, .13f, .18f, .9f, 3.8f, 0f, .008f, .007f, false),
                        BoneAt("RightHand", .49f, .72f, .48f, .60f, .13f, .18f, .9f, 3.8f, .42f, .008f, .007f, false),
                        BoneAt("Tail", .87f, .75f, .88f, .32f, .20f, .32f, 2.3f, 8.5f, 1.55f, .007f, .005f, false),
                        BoneAt("HairLeft", .25f, .43f, .14f, .65f, .15f, .27f, 1.7f, 4.0f, .95f, .004f, .004f, false),
                        BoneAt("Braid", .57f, .57f, .61f, .86f, .18f, .27f, 2.1f, 6.2f, 1.15f, .006f, .004f, false) };
                    break;
            }
            body.BreathX = .011f;
            body.BreathY = .007f;
            body.IdleTravelX = .001f;
            head.IdleTravelY = .0015f;
            head.WorkAngle = appearance == PetAppearance.ClaudeGirl ? 1.7f : 2.5f;
            head.WorkTravelY = appearance == PetAppearance.MilkFrog ? .008f : .004f;
            foreach (Bone bone in result)
            {
                switch (bone.Name)
                {
                    case "LeftHand":
                    case "RightHand":
                        bone.WorkAngle = appearance == PetAppearance.MilkFrog ? 4.2f : 2.4f;
                        bone.WorkTravelY = .009f;
                        break;
                    case "LeftWing":
                    case "RightWing":
                        bone.WorkAngle = bone.Name == "LeftWing" ? 5f : -5f;
                        break;
                    case "Tail":
                        bone.WorkAngle = 5f;
                        break;
                    case "Hat":
                    case "Pompom":
                        bone.WorkAngle = 4f;
                        bone.WorkTravelY = .010f;
                        break;
                }
            }
            return result;
        }

        private Eye[] CreateEyes(PetAppearance appearance)
        {
            Eye[] result = CreateEyeOpenings(appearance);
            PointF[][] safe = LashSafeRegions(appearance);
            PointF[][] corners;
            switch (appearance)
            {
                case PetAppearance.ClaudeGirl:
                    corners = new[] { new[] { new PointF(514,315), new PointF(585,328) },
                        new[] { new PointF(639,268), new PointF(704,270) } }; break;
                case PetAppearance.ChatGptGirl:
                    corners = new[] { new[] { new PointF(524,503), new PointF(598,504) },
                        new[] { new PointF(658,429), new PointF(730,413) } }; break;
                case PetAppearance.PhoebeChibi:
                    corners = new[] { new[] { new PointF(171,329), new PointF(219,329) },
                        new[] { new PointF(261,331), new PointF(313,331) } }; break;
                default:
                    corners = new[] { new[] { new PointF(330,567), new PointF(413,565) },
                        new[] { new PointF(518,515), new PointF(615,507) } }; break;
            }
            for (int index = 0; index < result.Length; index++)
            {
                Eye eye = result[index];
                eye.MaximumClosure = 1f;
                eye.Opening = eye.Outline;
                if (appearance != PetAppearance.MilkFrog)
                {
                    safe[index] = EncloseLashTips(safe[index]);
                    eye.BaseSafety = new PointF[safe[index].Length];
                    for (int point = 0; point < safe[index].Length; point++)
                        eye.BaseSafety[point] = new PointF(ModelX(safe[index][point].X / source.Width),
                            ModelY(safe[index][point].Y / source.Height));
                    eye.SourceLashOutline = ExpandForAntialiasing(safe[index], 3f);
                    eye.Outline = new PointF[eye.SourceLashOutline.Length];
                    for (int point = 0; point < eye.SourceLashOutline.Length; point++)
                        eye.Outline[point] = new PointF(ModelX(eye.SourceLashOutline[point].X / source.Width),
                            ModelY(eye.SourceLashOutline[point].Y / source.Height));
                    PointF a = corners[index][0], b = corners[index][1];
                    double angle = Math.Atan2(b.Y - a.Y, b.X - a.X);
                    eye.Cos = (float)Math.Cos(angle);
                    eye.Sin = (float)Math.Sin(angle);
                    eye.CornerU0 = (a.X - eye.SourceX) * eye.Cos + (a.Y - eye.SourceY) * eye.Sin;
                    eye.CornerV0 = -(a.X - eye.SourceX) * eye.Sin + (a.Y - eye.SourceY) * eye.Cos;
                    eye.CornerU1 = (b.X - eye.SourceX) * eye.Cos + (b.Y - eye.SourceY) * eye.Sin;
                    eye.CornerV1 = -(b.X - eye.SourceX) * eye.Sin + (b.Y - eye.SourceY) * eye.Cos;
                    eye.ProtectGold = appearance == PetAppearance.WhaleMaid && index == 1;
                    eye.PurpleFringe = appearance == PetAppearance.PhoebeChibi;
                }
                result[index] = eye;
            }
            return result;
        }

        private static PointF[] ExpandForAntialiasing(PointF[] polygon, float pixels)
        {
            float centerX = 0f, centerY = 0f;
            foreach (PointF point in polygon) { centerX += point.X; centerY += point.Y; }
            centerX /= polygon.Length; centerY /= polygon.Length;
            PointF[] result = new PointF[polygon.Length];
            for (int index = 0; index < polygon.Length; index++)
            {
                float dx = polygon[index].X - centerX, dy = polygon[index].Y - centerY;
                float length = Math.Max(1f, (float)Math.Sqrt(dx * dx + dy * dy));
                result[index] = new PointF(polygon[index].X + dx / length * pixels,
                    polygon[index].Y + dy / length * pixels);
            }
            return result;
        }

        // Concave gaps between individually marked lash tips can leave the
        // original lash root visible when the animated lid moves away.
        private static PointF[] EncloseLashTips(PointF[] points)
        {
            PointF[] sorted = (PointF[])points.Clone();
            Array.Sort(sorted, delegate(PointF a, PointF b)
            {
                int order = a.X.CompareTo(b.X);
                return order != 0 ? order : a.Y.CompareTo(b.Y);
            });
            List<PointF> hull = new List<PointF>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                for (int index = 0; index < sorted.Length; index++)
                {
                    PointF point = sorted[pass == 0 ? index : sorted.Length - 1 - index];
                    while (hull.Count >= start + 2)
                    {
                        PointF a = hull[hull.Count - 2], b = hull[hull.Count - 1];
                        if ((b.X - a.X) * (point.Y - a.Y) -
                            (b.Y - a.Y) * (point.X - a.X) > 0f) break;
                        hull.RemoveAt(hull.Count - 1);
                    }
                    hull.Add(point);
                }
                hull.RemoveAt(hull.Count - 1);
            }
            return hull.ToArray();
        }

        private static PointF[][] LashSafeRegions(PetAppearance appearance)
        {
            switch (appearance)
            {
                case PetAppearance.ClaudeGirl:
                    return new[]
                    {
                        new[] { new PointF(505,324),new PointF(515,312),new PointF(517,299),new PointF(531,290),
                            new PointF(548,285),new PointF(563,289),new PointF(577,300),new PointF(585,316),
                            new PointF(588,329),new PointF(575,339),new PointF(558,345),new PointF(535,346),new PointF(516,337) },
                        new[] { new PointF(633,272),new PointF(639,259),new PointF(651,245),new PointF(665,239),
                            new PointF(670,231),new PointF(678,239),new PointF(688,236),new PointF(697,229),
                            new PointF(700,239),new PointF(707,243),new PointF(709,260),new PointF(707,278),
                            new PointF(699,289),new PointF(679,299),new PointF(658,294),new PointF(644,284) }
                    };
                case PetAppearance.ChatGptGirl:
                    return new[]
                    {
                        new[] { new PointF(510,511),new PointF(520,499),new PointF(520,483),new PointF(532,475),
                            new PointF(546,466),new PointF(560,462),new PointF(576,465),new PointF(590,474),
                            new PointF(602,486),new PointF(604,504),new PointF(591,518),new PointF(569,527),
                            new PointF(546,526),new PointF(529,520) },
                        new[] { new PointF(646,435),new PointF(653,417),new PointF(665,405),new PointF(676,394),
                            new PointF(689,386),new PointF(697,377),new PointF(704,387),new PointF(716,376),
                            new PointF(720,388),new PointF(735,389),new PointF(738,405),new PointF(736,425),
                            new PointF(728,442),new PointF(710,453),new PointF(692,458),new PointF(673,451) }
                    };
                case PetAppearance.PhoebeChibi:
                    return new[]
                    {
                        new[] { new PointF(165,329),new PointF(171,310),new PointF(185,299),new PointF(201,299),
                            new PointF(216,308),new PointF(222,329),new PointF(215,348),new PointF(201,358),
                            new PointF(181,354),new PointF(169,341) },
                        new[] { new PointF(257,331),new PointF(262,313),new PointF(278,300),new PointF(295,300),
                            new PointF(309,312),new PointF(316,330),new PointF(311,349),new PointF(296,362),
                            new PointF(274,358),new PointF(261,344) }
                    };
                case PetAppearance.MilkFrog:
                    return null;
                default:
                    return new[]
                    {
                        new[] { new PointF(305,562),new PointF(318,547),new PointF(331,537),new PointF(338,524),
                            new PointF(354,529),new PointF(366,518),new PointF(382,519),new PointF(398,529),
                            new PointF(414,544),new PointF(418,563),new PointF(398,580),new PointF(372,589),
                            new PointF(346,584),new PointF(324,577) },
                        new[] { new PointF(516,513),new PointF(526,493),new PointF(539,483),new PointF(548,472),
                            new PointF(564,477),new PointF(576,466),new PointF(588,473),new PointF(603,481),
                            new PointF(615,497),new PointF(618,508),new PointF(601,529),new PointF(580,543),
                            new PointF(552,542),new PointF(530,532) }
                    };
            }
        }

        private Eye[] CreateEyeOpenings(PetAppearance appearance)
        {
            switch (appearance)
            {
                case PetAppearance.ClaudeGirl:
                // Calibrated against the 1254px original. The eye openings have
                // different local slopes; the old normalized estimates landed
                // on an iris edge / the right-side hair rather than the eyelids.
                return new[]
                {
                    EyeAt(550f, 317f, 38f, 26f, 10.4f, 596f, 328f, 1f,
                        new[] { new PointF(514,315), new PointF(523,303), new PointF(541,294),
                            new PointF(558,295), new PointF(574,308), new PointF(585,328),
                            new PointF(558,341), new PointF(536,343), new PointF(522,335) }),
                    EyeAt(673f, 271f, 36f, 26f, -10f, 642f, 308f, 1f,
                        new[] { new PointF(639,268), new PointF(648,253), new PointF(665,244),
                            new PointF(689,244), new PointF(703,249), new PointF(704,270),
                            new PointF(699,286), new PointF(678,296), new PointF(658,291),
                            new PointF(647,282) })
                };
                case PetAppearance.PhoebeChibi:
                    return new[]
                    {
                        EyeAt(195f, 329f, 26f, 27f, 0f, 238f, 326f, 1f,
                            new[] { new PointF(171,322), new PointF(178,311), new PointF(191,304),
                                new PointF(205,308), new PointF(216,319), new PointF(219,333),
                                new PointF(213,346), new PointF(200,353), new PointF(186,350),
                                new PointF(176,341) }),
                        EyeAt(286f, 331f, 28f, 28f, 0f, 245f, 333f, 1f,
                            new[] { new PointF(261,325), new PointF(268,314), new PointF(282,307),
                                new PointF(297,309), new PointF(308,319), new PointF(313,333),
                                new PointF(308,346), new PointF(295,356), new PointF(280,355),
                                new PointF(267,347) })
                    };
                case PetAppearance.ChatGptGirl:
                    return new[]
                    {
                        EyeAt(562f, 500f, 39f, 27f, .8f, 645f, 490f, 1f,
                            new[] { new PointF(524,503), new PointF(531,492), new PointF(543,483),
                                new PointF(557,476), new PointF(572,474), new PointF(585,481),
                                new PointF(595,493), new PointF(598,504), new PointF(586,516),
                                new PointF(566,523), new PointF(546,522), new PointF(532,515) }),
                        EyeAt(697f, 425f, 39f, 31f, -12.5f, 641f, 508f, 1f,
                            new[] { new PointF(658,429), new PointF(666,411), new PointF(682,398),
                                new PointF(703,390), new PointF(720,397), new PointF(730,413),
                                new PointF(728,434), new PointF(710,447), new PointF(692,454),
                                new PointF(677,448) })
                    };
                case PetAppearance.MilkFrog:
                    return new[]
                    {
                        EyeAt(691f, 138f, 38f, 35f, 0f, 749f, 182f, 1f,
                            new[] { new PointF(653,139), new PointF(657,122), new PointF(671,109),
                                new PointF(688,104), new PointF(705,108), new PointF(720,121),
                                new PointF(729,139), new PointF(722,156), new PointF(708,169),
                                new PointF(688,173), new PointF(671,167), new PointF(659,154) }),
                        EyeAt(779f, 143f, 9f, 28f, -8f, 753f, 160f, 1f,
                            new[] { new PointF(769,114), new PointF(777,120), new PointF(784,130),
                                new PointF(789,144), new PointF(788,158), new PointF(782,170),
                                new PointF(777,167), new PointF(774,152), new PointF(772,132) })
                    };
                default:
                    return new[]
                    {
                        EyeAt(372f, 558f, 43f, 29f, -1.4f, 426f, 633f, 1f,
                            new[] { new PointF(330,567), new PointF(338,551), new PointF(354,537),
                                new PointF(373,530), new PointF(390,535), new PointF(406,548),
                                new PointF(413,565), new PointF(394,577), new PointF(371,586),
                                new PointF(348,582) }),
                        EyeAt(566f, 512f, 48f, 30f, -4.7f, 602f, 589f, 1f,
                            new[] { new PointF(518,515), new PointF(530,499), new PointF(548,485),
                                new PointF(570,481), new PointF(591,488), new PointF(608,500),
                                new PointF(615,507), new PointF(599,526), new PointF(580,540),
                                new PointF(554,541), new PointF(532,531) })
                    };
            }
        }

        private Eye EyeAt(float centerX, float centerY, float halfWidth, float halfHeight,
            float degrees, float skinX, float skinY, float maximumClosure, PointF[] outline)
        {
            Eye eye = new Eye();
            eye.SourceX = centerX;
            eye.SourceY = centerY;
            eye.SourceHalfHeight = halfHeight;
            eye.X = ModelX(centerX / source.Width);
            eye.Y = ModelY(centerY / source.Height);
            eye.HalfWidth = halfWidth / sourceBounds.Width * ModelScale;
            eye.HalfHeight = halfHeight / sourceBounds.Height * ModelScale;
            eye.SourceHalfWidth = halfWidth;
            eye.Cos = (float)Math.Cos(degrees * Math.PI / 180d);
            eye.Sin = (float)Math.Sin(degrees * Math.PI / 180d);
            eye.SkinX = ModelX(skinX / source.Width);
            eye.SkinY = ModelY(skinY / source.Height);
            eye.MaximumClosure = maximumClosure;
            if (outline != null)
            {
                eye.Outline = new PointF[outline.Length];
                for (int index = 0; index < outline.Length; index++)
                    eye.Outline[index] = new PointF(ModelX(outline[index].X / source.Width),
                        ModelY(outline[index].Y / source.Height));
            }
            return eye;
        }

#if USAGEPEEK_QA
        internal PointF GetJointPositionForTesting(string name)
        {
            if (rendered == null) throw new InvalidOperationException("Render a pose first.");
            for (int joint = 0; joint < bones.Length; joint++)
            {
                if (bones[joint].Name != name) continue;
                float sourceX = bones[joint].CenterX * width;
                float sourceY = bones[joint].CenterY * height;
                return MapModelPoint(sourceX, sourceY);
            }
            throw new ArgumentException("Unknown rig joint.", "name");
        }
#endif

        // Input coordinates are pixels of the original PNG, before cropping,
        // padding or skinning. The result belongs to the current Render surface.
        internal PointF MapSourcePoint(PointF originalPixelPoint)
        {
            if (rendered == null) throw new InvalidOperationException("Render a pose first.");
            return MapModelPoint(ModelX(originalPixelPoint.X / source.Width) * width,
                ModelY(originalPixelPoint.Y / source.Height) * height);
        }

        private PointF MapModelPoint(float sourceX, float sourceY)
        {
                float x = sourceX, y = sourceY;
                // Invert the same continuous skinning field used by Rasterize.
                for (int iteration = 0; iteration < 5; iteration++)
                {
                    int column = Math.Max(0, Math.Min(MeshColumns - 1, (int)(x / width * MeshColumns)));
                    int row = Math.Max(0, Math.Min(MeshRows - 1, (int)(y / height * MeshRows)));
                    while (column < MeshColumns - 1 && x >= columns[column + 1]) column++;
                    while (column > 0 && x < columns[column]) column--;
                    while (row < MeshRows - 1 && y >= rows[row + 1]) row++;
                    while (row > 0 && y < rows[row]) row--;
                    int point = row * (MeshColumns + 1) + column;
                    float fx = Math.Max(0f, Math.Min(1f, (x - columns[column]) /
                        Math.Max(1, columns[column + 1] - columns[column])));
                    float fy = Math.Max(0f, Math.Min(1f, (y - rows[row]) /
                        Math.Max(1, rows[row + 1] - rows[row])));
                    float topX = mappedX[point] + (mappedX[point + 1] - mappedX[point]) * fx;
                    float topY = mappedY[point] + (mappedY[point + 1] - mappedY[point]) * fx;
                    int below = point + MeshColumns + 1;
                    float bottomX = mappedX[below] + (mappedX[below + 1] - mappedX[below]) * fx;
                    float bottomY = mappedY[below] + (mappedY[below + 1] - mappedY[below]) * fx;
                    x += sourceX - (topX + (bottomX - topX) * fy);
                    y += sourceY - (topY + (bottomY - topY) * fy);
                }
                return new PointF(x, y);
        }

        public void Dispose()
        {
            if (rendered != null) rendered.Dispose();
            rendered = null;
            texture = null;
            pixels = null;
        }

        private sealed class Bone
        {
            internal string Name;
            internal float PivotX, PivotY, CenterX, CenterY, RadiusX, RadiusY;
            internal float IdleAngle, WalkAngle, Phase, IdleTravelX, IdleTravelY;
            internal float WalkTravelX, WalkLiftY, BreathX, BreathY;
            internal float WorkAngle, WorkTravelY;
            internal bool IsFoot;
        }

        private struct BoneTransform
        {
            internal float PivotX, PivotY, Cos, Sin, ShiftX, ShiftY, ScaleX, ScaleY;
        }

        private struct Eye
        {
            internal float X, Y, HalfWidth, HalfHeight, SkinX, SkinY, MaximumClosure;
            internal float SourceHalfWidth, Cos, Sin;
            internal PointF[] Outline;
            internal PointF[] Opening, SourceLashOutline, BaseSafety;
            internal float SourceX, SourceY, SourceHalfHeight, CornerU0, CornerV0, CornerU1, CornerV1;
            internal bool ProtectGold, PurpleFringe;
            internal LashProfile Lashes;
            internal uint SkinColor, LineColor;
        }

        private sealed class LashProfile
        {
            internal const int Samples = 128;
            internal const int TextureRows = 8;
            internal const int SkinSize = 32;
            internal const int SdfSize = 64;
            internal float MinimumU, MaximumU, MinimumV, MaximumV;
            internal float BaseMinimumU, BaseMaximumU, ClosedThickness;
            internal readonly float[] SafeTop = new float[Samples];
            internal readonly float[] SafeBottom = new float[Samples];
            internal readonly float[] BaseSafeTop = new float[Samples];
            internal readonly float[] BaseSafeBottom = new float[Samples];
            internal float[] BaseSdf;
            internal readonly float[] Upper = new float[Samples];
            internal readonly float[] Lower = new float[Samples];
            internal readonly float[] UpperThickness = new float[Samples];
            internal readonly float[] LowerThickness = new float[Samples];
            internal readonly uint[] UpperTexture = new uint[Samples * TextureRows];
            internal readonly uint[] LowerTexture = new uint[Samples * TextureRows];
            internal readonly uint[] SkinTexture = new uint[SkinSize * SkinSize];
        }

        private struct SkinAnchor
        {
            internal float U, V, R, G, B;
        }
    }
}
