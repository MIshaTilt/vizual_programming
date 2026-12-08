using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace CrowdCity.Editor
{
    public static class CrowdCityCasualGearBuilder
    {
        public const string FightClipPath = "Assets/PolyOne/Free Stickman/Animation/Fight.anim";

        public const string CPTexturePath = "Assets/Textures/Tex_CPBeanie.png";
        public const string CPMaterialPath = "Assets/Materials/Mat_CPBeanie.mat";
        public const string CPMeshPath = "Assets/Meshes/Casual_CPBeanie.asset";

        public const string SITexturePath = "Assets/Textures/Tex_StoneIslandPatch.png";
        public const string SIMaterialPath = "Assets/Materials/Mat_StoneIslandPatch.mat";
        public const string SIMeshPath = "Assets/Meshes/Casual_StoneIslandPatch.asset";

        public const string BurberryTexturePath = "Assets/Textures/Tex_BurberryScarf.png";
        public const string BurberryMaterialPath = "Assets/Materials/Mat_BurberryScarf.mat";
        public const string BurberryMeshPath = "Assets/Meshes/Casual_BurberryScarf.asset";

        public struct GearAssetBundle
        {
            public AnimationClip FightClip;
            public Mesh CPBeanieMesh;
            public Material CPBeanieMat;
            public Mesh StoneIslandMesh;
            public Material StoneIslandMat;
            public Mesh BurberryScarfMesh;
            public Material BurberryScarfMat;
        }

        public static GearAssetBundle BuildAllCasualAssets()
        {
            EnsureDir("Assets/Textures");
            EnsureDir("Assets/Materials");
            EnsureDir("Assets/Meshes");

            AnimationClip fightClip = BuildFightAnimationClip();

            Texture2D cpTex = GenerateCPBeanieTexture();
            Material cpMat = CreateOrUpdateGearMaterial(CPMaterialPath, cpTex, smoothness: 0.28f, metallic: 0.08f);
            Mesh cpMesh = BuildCPBeanieMesh();

            Texture2D siTex = GenerateStoneIslandPatchTexture();
            Material siMat = CreateOrUpdateGearMaterial(SIMaterialPath, siTex, smoothness: 0.42f, metallic: 0.05f);
            Mesh siMesh = BuildStoneIslandPatchMesh();

            Texture2D burbTex = GenerateBurberryPlaidTexture();
            Material burbMat = CreateOrUpdateGearMaterial(BurberryMaterialPath, burbTex, smoothness: 0.22f, metallic: 0.0f);
            Mesh burbMesh = BuildBurberryScarfMesh();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            return new GearAssetBundle
            {
                FightClip = fightClip,
                CPBeanieMesh = cpMesh,
                CPBeanieMat = cpMat,
                StoneIslandMesh = siMesh,
                StoneIslandMat = siMat,
                BurberryScarfMesh = burbMesh,
                BurberryScarfMat = burbMat
            };
        }

        private static void EnsureDir(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string[] parts = assetPath.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }
                cur = next;
            }
        }

        // -------------------------------------------------------------------------
        // 1. PROCEDURAL HUMANOID FIGHT ANIMATION (1-2 Brawl Combo, 0.44s loop)
        // -------------------------------------------------------------------------
        public static AnimationClip BuildFightAnimationClip()
        {
            AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(FightClipPath);
            if (clip == null)
            {
                clip = new AnimationClip();
                AssetDatabase.CreateAsset(clip, FightClipPath);
            }
            else
            {
                clip.ClearCurves();
            }

            clip.frameRate = 60f;
            float dur = 0.44f;

            // Root slight combat bob + upright rotation
            SetMuscleCurve(clip, "RootT.x", dur, 0f, 0.01f, 0f, -0.01f, 0f);
            SetMuscleCurve(clip, "RootT.y", dur, -0.04f, -0.02f, -0.045f, -0.02f, -0.04f);
            SetMuscleCurve(clip, "RootT.z", dur, 0f, 0.02f, 0f, 0.02f, 0f);
            SetMuscleCurve(clip, "RootQ.x", dur, 0f, 0f, 0f, 0f, 0f);
            SetMuscleCurve(clip, "RootQ.y", dur, 0f, 0.08f, 0f, -0.08f, 0f);
            SetMuscleCurve(clip, "RootQ.z", dur, 0f, 0f, 0f, 0f, 0f);
            SetMuscleCurve(clip, "RootQ.w", dur, 1f, 0.996f, 1f, 0.996f, 1f);

            // Combat lean & torso twist into each punch
            SetMuscleCurve(clip, "Spine Front-Back", dur, 0.24f, 0.30f, 0.24f, 0.30f, 0.24f);
            SetMuscleCurve(clip, "Spine Twist Left-Right", dur, 0.0f, 0.35f, 0.0f, -0.35f, 0.0f);
            SetMuscleCurve(clip, "Chest Front-Back", dur, 0.16f, 0.22f, 0.16f, 0.22f, 0.16f);
            SetMuscleCurve(clip, "Chest Twist Left-Right", dur, 0.0f, 0.48f, 0.0f, -0.48f, 0.0f);
            SetMuscleCurve(clip, "UpperChest Twist Left-Right", dur, 0.0f, 0.30f, 0.0f, -0.30f, 0.0f);
            SetMuscleCurve(clip, "Head Nod Down-Up", dur, 0.15f, 0.10f, 0.15f, 0.10f, 0.15f);

            // Fighting stance legs
            SetMuscleCurve(clip, "Left Upper Leg Front-Back", dur, 0.35f, 0.42f, 0.30f, 0.25f, 0.35f);
            SetMuscleCurve(clip, "Left Lower Leg Stretch", dur, 0.48f, 0.55f, 0.45f, 0.42f, 0.48f);
            SetMuscleCurve(clip, "Right Upper Leg Front-Back", dur, -0.15f, -0.22f, -0.15f, 0.15f, -0.15f);
            SetMuscleCurve(clip, "Right Lower Leg Stretch", dur, 0.50f, 0.45f, 0.50f, 0.55f, 0.50f);

            // Left arm: punches at t=0.11s, back in tight chin guard at t=0.33s
            SetMuscleCurve(clip, "Left Shoulder Front-Back", dur, 0.10f, 0.55f, 0.05f, -0.10f, 0.10f);
            SetMuscleCurve(clip, "Left Arm Down-Up", dur, 0.12f, 0.32f, 0.14f, 0.10f, 0.12f);
            SetMuscleCurve(clip, "Left Arm Front-Back", dur, 0.18f, 0.92f, 0.12f, -0.10f, 0.18f);
            SetMuscleCurve(clip, "Left Arm Twist In-Out", dur, -0.2f, 0.35f, -0.2f, -0.30f, -0.2f);
            SetMuscleCurve(clip, "Left Forearm Stretch", dur, -0.72f, 0.92f, -0.70f, -0.78f, -0.72f);

            // Right arm: guard at t=0.11s, heavy cross punch at t=0.33s
            SetMuscleCurve(clip, "Right Shoulder Front-Back", dur, 0.10f, -0.10f, 0.05f, 0.58f, 0.10f);
            SetMuscleCurve(clip, "Right Arm Down-Up", dur, 0.12f, 0.10f, 0.14f, 0.34f, 0.12f);
            SetMuscleCurve(clip, "Right Arm Front-Back", dur, 0.18f, -0.10f, 0.12f, 0.94f, 0.18f);
            SetMuscleCurve(clip, "Right Arm Twist In-Out", dur, -0.2f, -0.30f, -0.2f, 0.35f, -0.2f);
            SetMuscleCurve(clip, "Right Forearm Stretch", dur, -0.72f, -0.78f, -0.70f, 0.94f, -0.72f);

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            settings.keepOriginalPositionY = true;
            settings.keepOriginalPositionXZ = true;
            settings.keepOriginalOrientation = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            EditorUtility.SetDirty(clip);
            return clip;
        }

        private static void SetMuscleCurve(AnimationClip clip, string attr, float dur, float v0, float v1, float v2, float v3, float v4)
        {
            var curve = new AnimationCurve(
                new Keyframe(0f, v0),
                new Keyframe(dur * 0.25f, v1),
                new Keyframe(dur * 0.50f, v2),
                new Keyframe(dur * 0.75f, v3),
                new Keyframe(dur, v4));
            clip.SetCurve("", typeof(Animator), attr, curve);
        }

        // -------------------------------------------------------------------------
        // 2. C.P. COMPANY GOGGLE BEANIE (Head socket)
        // -------------------------------------------------------------------------
        private static Texture2D GenerateCPBeanieTexture()
        {
            const int w = 256, h = 256;
            Color32[] px = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (y >= h / 2)
                    {
                        // Upper half: dark charcoal ribbed wool knit
                        float rib = 0.5f + 0.5f * Mathf.Sin(x * 0.45f);
                        float grain = ((x * 37 ^ y * 17) & 7) / 7f * 0.04f;
                        byte r = (byte)Mathf.Clamp((36 + rib * 16 + grain * 40), 0, 255);
                        byte g = (byte)Mathf.Clamp((39 + rib * 16 + grain * 40), 0, 255);
                        byte b = (byte)Mathf.Clamp((46 + rib * 18 + grain * 45), 0, 255);
                        px[y * w + x] = new Color32(r, g, b, 255);
                    }
                    else if (x < w / 2)
                    {
                        // Bottom-left: matte black/gunmetal goggle frame rim
                        px[y * w + x] = new Color32(28, 30, 34, 255);
                    }
                    else
                    {
                        // Bottom-right: dark olive-smoke glossy goggle lens with highlight
                        float u = (x - w * 0.75f) / (w * 0.25f);
                        float v = (y - h * 0.25f) / (h * 0.25f);
                        float dist = Mathf.Sqrt(u * u + v * v);
                        float glint = Mathf.Clamp01(1f - Mathf.Sqrt((u + 0.35f) * (u + 0.35f) + (v - 0.35f) * (v - 0.35f)) * 2.2f);
                        byte r = (byte)Mathf.Clamp(30 + glint * 170 - dist * 12, 10, 255);
                        byte g = (byte)Mathf.Clamp(44 + glint * 185 - dist * 12, 16, 255);
                        byte b = (byte)Mathf.Clamp(38 + glint * 165 - dist * 10, 14, 255);
                        px[y * w + x] = new Color32(r, g, b, 255);
                    }
                }
            }

            return SaveTexturePng(CPTexturePath, w, h, px, FilterMode.Bilinear);
        }

        private static Mesh BuildCPBeanieMesh()
        {
            var builder = new MeshBuilder();

            // Knit beanie dome & cuff in Head local space (stickman head radius ~0.165, top at y=0.338)
            float[] ringY = { 0.195f, 0.265f, 0.268f, 0.315f, 0.356f, 0.378f };
            float[] ringR = { 0.188f, 0.192f, 0.182f, 0.164f, 0.118f, 0.025f };
            int segs = 16;

            int ringCount = ringY.Length;
            int[][] ringVerts = new int[ringCount][];
            for (int r = 0; r < ringCount; r++)
            {
                ringVerts[r] = new int[segs + 1];
                float vCoord = Mathf.Lerp(0.55f, 0.98f, r / (float)(ringCount - 1));
                for (int s = 0; s <= segs; s++)
                {
                    float a = (s / (float)segs) * Mathf.PI * 2f;
                    float x = Mathf.Sin(a) * ringR[r];
                    float z = Mathf.Cos(a) * ringR[r] - 0.008f;
                    ringVerts[r][s] = builder.AddVertex(new Vector3(x, ringY[r], z), new Vector2(s / (float)segs, vCoord));
                }
            }

            for (int r = 0; r < ringCount - 1; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    builder.AddQuad(ringVerts[r][s], ringVerts[r][s + 1], ringVerts[r + 1][s + 1], ringVerts[r + 1][s]);
                }
            }

            // Close top cap
            int topCenter = builder.AddVertex(new Vector3(0f, 0.382f, -0.008f), new Vector2(0.5f, 0.99f));
            for (int s = 0; s < segs; s++)
            {
                builder.AddTri(ringVerts[ringCount - 1][s], ringVerts[ringCount - 1][s + 1], topCenter);
            }

            // Two signature C.P. Company goggle lenses on the front cuff (+Z)
            AddGoggleLens(builder, new Vector3(-0.062f, 0.232f, 0.185f), Quaternion.Euler(4f, -18f, 0f), bezelR: 0.044f, lensR: 0.032f);
            AddGoggleLens(builder, new Vector3(0.062f, 0.232f, 0.185f), Quaternion.Euler(4f, 18f, 0f), bezelR: 0.044f, lensR: 0.032f);

            // Center strap/bridge between the two lenses
            builder.AddBox(new Vector3(0f, 0.232f, 0.194f), new Vector3(0.046f, 0.024f, 0.014f), Quaternion.identity, new Rect(0.05f, 0.05f, 0.35f, 0.35f));

            return SaveMeshAsset(builder.ToMesh("Casual_CPBeanie"), CPMeshPath);
        }

        private static void AddGoggleLens(MeshBuilder b, Vector3 center, Quaternion rot, float bezelR, float lensR)
        {
            int segs = 12;
            Vector3 fwd = rot * Vector3.forward;
            float depth = 0.016f;

            int[] backOuter = new int[segs];
            int[] frontOuter = new int[segs];
            int[] frontInner = new int[segs];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                Vector3 radial = rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                backOuter[i] = b.AddVertex(center + radial * bezelR - fwd * 0.006f, new Vector2(0.25f, 0.25f));
                frontOuter[i] = b.AddVertex(center + radial * bezelR + fwd * depth, new Vector2(0.25f, 0.25f));
                frontInner[i] = b.AddVertex(center + radial * lensR + fwd * (depth + 0.002f), new Vector2(0.75f + 0.20f * Mathf.Cos(a), 0.25f + 0.20f * Mathf.Sin(a)));
            }

            int lensCenter = b.AddVertex(center + fwd * (depth + 0.005f), new Vector2(0.75f, 0.25f));

            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                b.AddQuad(backOuter[i], backOuter[n], frontOuter[n], frontOuter[i]);
                b.AddQuad(frontOuter[i], frontOuter[n], frontInner[n], frontInner[i]);
                b.AddTri(frontInner[i], frontInner[n], lensCenter);
            }
        }

        // -------------------------------------------------------------------------
        // 3. STONE ISLAND COMPASS PATCH ONLY (LeftArm socket, outward -Z face)
        // -------------------------------------------------------------------------
        private static Texture2D GenerateStoneIslandPatchTexture()
        {
            const int w = 256, h = 128;
            Color32[] px = new Color32[w * h];

            Color32 bgBlack = new Color32(18, 19, 24, 255);
            Color32 stitchGold = new Color32(196, 158, 56, 255);
            Color32 greenRing = new Color32(34, 150, 74, 255);
            Color32 compassGold = new Color32(246, 200, 48, 255);
            Color32 btnDark = new Color32(38, 38, 44, 255);
            Color32 btnHighlight = new Color32(95, 95, 105, 255);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color32 col = bgBlack;

                    // Outer stitched border
                    if (x < 6 || x >= w - 6 || y < 6 || y >= h - 6)
                    {
                        col = ((x + y) % 10 < 6) ? stitchGold : new Color32(30, 30, 35, 255);
                    }

                    // Left & Right button discs
                    float dxL = x - 28f, dyL = y - 64f;
                    float dxR = x - (w - 28f), dyR = y - 64f;
                    float dBtnL = Mathf.Sqrt(dxL * dxL + dyL * dyL);
                    float dBtnR = Mathf.Sqrt(dxR * dxR + dyR * dyR);
                    if (dBtnL < 14f || dBtnR < 14f)
                    {
                        float dBtn = Mathf.Min(dBtnL, dBtnR);
                        col = dBtn > 10.5f ? btnHighlight : btnDark;
                    }

                    // Center compass ring & 8-point star
                    float cx = x - 128f, cy = y - 64f;
                    float dist = Mathf.Sqrt(cx * cx + cy * cy);
                    if (dist >= 34f && dist <= 44f)
                    {
                        col = greenRing;
                    }
                    else if (dist < 34f)
                    {
                        float ang = Mathf.Atan2(cy, cx);
                        // 4 major points (0, 90, 180, 270) + 4 minor points (45 deg offset)
                        float aMajor = Mathf.Abs(Mathf.Sin(ang * 2f));
                        float aMinor = Mathf.Abs(Mathf.Cos(ang * 2f));
                        float starR = Mathf.Max(
                            33f * Mathf.Pow(1f - aMajor, 3f),
                            22f * Mathf.Pow(1f - aMinor, 3f));
                        if (dist <= starR || dist < 6f)
                        {
                            col = compassGold;
                        }
                    }

                    // Subtle top/bottom arc gold emblem bars
                    if (Mathf.Abs(cx) < 42f && ((y >= 11 && y <= 17) || (y >= h - 18 && y <= h - 12)))
                    {
                        col = stitchGold;
                    }

                    px[y * w + x] = col;
                }
            }

            return SaveTexturePng(SITexturePath, w, h, px, FilterMode.Bilinear);
        }

        private static Mesh BuildStoneIslandPatchMesh()
        {
            var builder = new MeshBuilder();

            // Curved rectangular plaque wrapping around the outer (-Z) sleeve of LeftArm.
            // LeftArm->LeftForeArm runs along +Y (length 0.31m). Local -Z faces outward-left when arm lowers.
            int segs = 10;
            float yBot = 0.055f;
            float yTop = 0.165f;
            float rIn = 0.068f;
            float rOut = 0.080f;
            float arcHalf = 58f * Mathf.Deg2Rad;

            int[] frontBot = new int[segs + 1];
            int[] frontTop = new int[segs + 1];
            int[] backBot = new int[segs + 1];
            int[] backTop = new int[segs + 1];

            for (int i = 0; i <= segs; i++)
            {
                float t = i / (float)segs;
                float a = Mathf.Lerp(-arcHalf, arcHalf, t);
                Vector3 radial = new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a));

                Vector3 pOutBot = radial * rOut + new Vector3(0f, yBot, 0f);
                Vector3 pOutTop = radial * rOut + new Vector3(0f, yTop, 0f);
                Vector3 pInBot = radial * rIn + new Vector3(0f, yBot, 0f);
                Vector3 pInTop = radial * rIn + new Vector3(0f, yTop, 0f);

                frontBot[i] = builder.AddVertex(pOutBot, new Vector2(t, 0f));
                frontTop[i] = builder.AddVertex(pOutTop, new Vector2(t, 1f));
                backBot[i] = builder.AddVertex(pInBot, new Vector2(0.02f, 0.02f));
                backTop[i] = builder.AddVertex(pInTop, new Vector2(0.02f, 0.98f));
            }

            for (int i = 0; i < segs; i++)
            {
                // Outer emblem face
                builder.AddQuad(frontBot[i], frontTop[i], frontTop[i + 1], frontBot[i + 1]);
                // Inner face
                builder.AddQuad(backBot[i + 1], backTop[i + 1], backTop[i], backBot[i]);
                // Top & bottom edges
                builder.AddQuad(frontTop[i], backTop[i], backTop[i + 1], frontTop[i + 1]);
                builder.AddQuad(backBot[i], frontBot[i], frontBot[i + 1], backBot[i + 1]);
            }
            // Left & right end caps
            builder.AddQuad(backBot[0], backTop[0], frontTop[0], frontBot[0]);
            builder.AddQuad(frontBot[segs], frontTop[segs], backTop[segs], backBot[segs]);

            return SaveMeshAsset(builder.ToMesh("Casual_StoneIslandPatch"), SIMeshPath);
        }

        // -------------------------------------------------------------------------
        // 4. BURBERRY NOVA CHECK PLAID SCARF (Neck socket)
        // -------------------------------------------------------------------------
        private static Texture2D GenerateBurberryPlaidTexture()
        {
            const int w = 256, h = 256;
            Color32[] px = new Color32[w * h];

            Color camel = new Color(0.84f, 0.69f, 0.47f, 1f);
            Color black = new Color(0.11f, 0.10f, 0.10f, 1f);
            Color cream = new Color(0.95f, 0.92f, 0.87f, 1f);
            Color red = new Color(0.76f, 0.12f, 0.14f, 1f);

            for (int y = 0; y < h; y++)
            {
                float v = (y % 128) / 128f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x % 128) / 128f;

                    bool hBlack = IsBlackStripe(v);
                    bool vBlack = IsBlackStripe(u);
                    bool hCream = IsCreamStripe(v);
                    bool vCream = IsCreamStripe(u);
                    bool hRed = Mathf.Abs(v - 0.50f) < 0.022f;
                    bool vRed = Mathf.Abs(u - 0.50f) < 0.022f;

                    Color c = camel;
                    if (hCream) c = Color.Lerp(c, cream, 0.65f);
                    if (vCream) c = Color.Lerp(c, cream, 0.65f);
                    if (hBlack || vBlack) c = black;
                    if (hRed || vRed) c = red;

                    px[y * w + x] = (Color32)c;
                }
            }

            return SaveTexturePng(BurberryTexturePath, w, h, px, FilterMode.Bilinear);
        }

        private static bool IsBlackStripe(float t)
        {
            return Mathf.Abs(t - 0.10f) < 0.025f || Mathf.Abs(t - 0.18f) < 0.025f || Mathf.Abs(t - 0.26f) < 0.025f;
        }

        private static bool IsCreamStripe(float t)
        {
            return Mathf.Abs(t - 0.72f) < 0.045f || Mathf.Abs(t - 0.86f) < 0.045f;
        }

        private static Mesh BuildBurberryScarfMesh()
        {
            var builder = new MeshBuilder();

            // Snug wrapped collar ring around Neck (Neck->Head is +0.073m, shoulder top ~ -0.05m)
            int segs = 16;
            float rIn = 0.095f;
            float rOut = 0.168f;
            float yBot = -0.048f;
            float yTop = 0.058f;

            int[] oBot = new int[segs + 1];
            int[] oTop = new int[segs + 1];
            int[] iBot = new int[segs + 1];
            int[] iTop = new int[segs + 1];

            for (int s = 0; s <= segs; s++)
            {
                float t = s / (float)segs;
                float a = t * Mathf.PI * 2f;
                Vector3 radial = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));

                oBot[s] = builder.AddVertex(radial * rOut + new Vector3(0f, yBot, 0f), new Vector2(t * 3f, 0f));
                oTop[s] = builder.AddVertex(radial * rOut + new Vector3(0f, yTop, 0f), new Vector2(t * 3f, 1f));
                iBot[s] = builder.AddVertex(radial * rIn + new Vector3(0f, yBot, 0f), new Vector2(t * 3f, 0f));
                iTop[s] = builder.AddVertex(radial * rIn + new Vector3(0f, yTop, 0f), new Vector2(t * 3f, 1f));
            }

            for (int s = 0; s < segs; s++)
            {
                builder.AddQuad(oBot[s], oBot[s + 1], oTop[s + 1], oTop[s]); // Outer ring (+outward)
                builder.AddQuad(iBot[s + 1], iBot[s], iTop[s], iTop[s + 1]); // Inner ring (-inward)
                builder.AddQuad(iTop[s], oTop[s], oTop[s + 1], iTop[s + 1]); // Top face (+Y)
                builder.AddQuad(oBot[s], iBot[s], iBot[s + 1], oBot[s + 1]); // Bottom face (-Y)
            }

            // Two draped chest tails (+Z forward) + short shoulder knot tail (-Z/right) for high visibility
            Rect tailUv = new Rect(0f, 0f, 1f, 2f);
            builder.AddBox(new Vector3(-0.042f, -0.165f, 0.145f), new Vector3(0.088f, 0.250f, 0.032f), Quaternion.Euler(-10f, 0f, -6f), tailUv);
            builder.AddBox(new Vector3(0.045f, -0.140f, 0.156f), new Vector3(0.084f, 0.205f, 0.030f), Quaternion.Euler(-12f, 0f, 8f), tailUv);
            builder.AddBox(new Vector3(0.030f, -0.095f, -0.142f), new Vector3(0.090f, 0.155f, 0.030f), Quaternion.Euler(14f, 0f, -8f), tailUv);

            return SaveMeshAsset(builder.ToMesh("Casual_BurberryScarf"), BurberryMeshPath);
        }

        // -------------------------------------------------------------------------
        // SHARED ASSET HELPERS
        // -------------------------------------------------------------------------
        private static Texture2D SaveTexturePng(string path, int w, int h, Color32[] pixels, FilterMode filter)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(Directory.GetCurrentDirectory(), path), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = filter;
                importer.sRGBTexture = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Material CreateOrUpdateGearMaterial(string matPath, Texture2D baseMap, float smoothness, float metallic)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Standard");

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = urpLit;
            }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseMap);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", baseMap);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh SaveMeshAsset(Mesh mesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                existing.SetVertices(new List<Vector3>(mesh.vertices));
                existing.SetUVs(0, new List<Vector2>(mesh.uv));
                existing.SetTriangles(mesh.triangles, 0);
                existing.RecalculateNormals();
                existing.RecalculateBounds();
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(mesh, assetPath);
            EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private sealed class MeshBuilder
        {
            private readonly List<Vector3> _verts = new List<Vector3>();
            private readonly List<Vector2> _uvs = new List<Vector2>();
            private readonly List<int> _tris = new List<int>();

            public int AddVertex(Vector3 p, Vector2 uv)
            {
                int idx = _verts.Count;
                _verts.Add(p);
                _uvs.Add(uv);
                return idx;
            }

            public void AddTri(int a, int b, int c)
            {
                _tris.Add(a);
                _tris.Add(b);
                _tris.Add(c);
            }

            public void AddQuad(int a, int b, int c, int d)
            {
                // Split into two triangles with outward winding
                AddTri(a, b, c);
                AddTri(a, c, d);
            }

            public void AddBox(Vector3 center, Vector3 size, Quaternion rot, Rect uvRect)
            {
                Vector3 h = size * 0.5f;
                Vector3[] corners =
                {
                    new Vector3(-h.x, -h.y, -h.z),
                    new Vector3( h.x, -h.y, -h.z),
                    new Vector3( h.x,  h.y, -h.z),
                    new Vector3(-h.x,  h.y, -h.z),
                    new Vector3(-h.x, -h.y,  h.z),
                    new Vector3( h.x, -h.y,  h.z),
                    new Vector3( h.x,  h.y,  h.z),
                    new Vector3(-h.x,  h.y,  h.z)
                };
                for (int i = 0; i < 8; i++) corners[i] = center + rot * corners[i];

                // 6 outward faces
                AddFace(corners[0], corners[3], corners[2], corners[1], uvRect); // -Z
                AddFace(corners[5], corners[6], corners[7], corners[4], uvRect); // +Z
                AddFace(corners[4], corners[7], corners[3], corners[0], uvRect); // -X
                AddFace(corners[1], corners[2], corners[6], corners[5], uvRect); // +X
                AddFace(corners[3], corners[7], corners[6], corners[2], uvRect); // +Y
                AddFace(corners[4], corners[0], corners[1], corners[5], uvRect); // -Y
            }

            private void AddFace(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Rect uv)
            {
                int i0 = AddVertex(p0, new Vector2(uv.xMin, uv.yMin));
                int i1 = AddVertex(p1, new Vector2(uv.xMin, uv.yMax));
                int i2 = AddVertex(p2, new Vector2(uv.xMax, uv.yMax));
                int i3 = AddVertex(p3, new Vector2(uv.xMax, uv.yMin));
                AddQuad(i0, i1, i2, i3);
            }

            public Mesh ToMesh(string name)
            {
                Mesh m = new Mesh { name = name };
                m.SetVertices(_verts);
                m.SetUVs(0, _uvs);
                m.SetTriangles(_tris, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
