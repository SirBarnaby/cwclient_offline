using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Weather for the match: clear, rain or storm, as picked in the create game window.
    /// Rain builds up over a few seconds and brings everything with it: streaks in the air that
    /// stop at roofs, splashes where they land, drops on the lens, a wet and misty world, the sound
    /// of rain (duller under a roof) and, in a storm, wind gusts, lightning and thunder.
    /// </summary>
    internal static class WeatherDirector
    {
        internal const string LightningName = "CW Kex lightning";

        /// <summary>"clear", "rain" or "storm"; set by the plugin from the host's choice.</summary>
        internal static string Wanted = "clear";

        /// <summary>0..1: how much rain is falling right now (eased).</summary>
        internal static float Amount { get; private set; }

        /// <summary>0..1: how open the sky is above the player (1 in the open, 0 under a roof).</summary>
        internal static float OpenSky { get; private set; }

        /// <summary>
        /// For the self-test only: rain lands on the gun as if the sky were open. The test's spawn is
        /// often under a roof, where no drop reaches the gun, and the picture is of how drops are drawn.
        /// </summary>
        internal static bool GunUnderOpenSky;

        /// <summary>For the self-test: parts of the rain left out, to see what each costs (a sum of the Off values).</summary>
        internal static int TestOff;
        internal const int OffMirror = 1, OffWalls = 2, OffGun = 4, OffDrops = 8, OffWorld = 16, OffSheets = 32;

        private static bool On(int part) { return (TestOff & part) == 0; }

        private static RoofMap _roof;
        private static RainField _rain;
        private static RainWorld _world;
        private static int _rainDrops;
        private static Wetness _wet;
        private static ScreenDrops _lens;
        private static GunRain _gun;
        private static Overcast _sky;
        private static RainCurtains _curtains;
        private static Bolt _bolt;
        private static PuddleMirror _mirror;
        private static WallWater _walls;
        private static PuddleMirrorHook _mirrorHook;
        private static readonly System.Action<Camera> AlsoInMirror = c => { if (_sky != null) _sky.Draw(c); };
        private static readonly RainCurtains[] ExtraCurtains = new RainCurtains[3];

        /// <summary>For the self-test: what the rain on the gun found to land on, and how many beads sit on it now.</summary>
        internal static string GunRainReport
        {
            get { return _gun == null ? "not raining on a gun" : _gun.LandingPoints + " landing points, " + _gun.Beads + " beads"; }
        }

        /// <summary>For the self-test: where the drops on the gun are drawn and by which camera.</summary>
        internal static string GunRainDraw { get { return _gun == null ? "no rain on a gun" : _gun.Describe(FxHost.View); } }

        /// <summary>For the self-test: how many drops sit on the gun now.</summary>
        internal static int GunBeads { get { return _gun == null ? 0 : _gun.Beads; } }

        /// <summary>For the self-test: the edges water pours off and the puddles found around the player.</summary>
        internal static string WorldReport
        {
            get { return _world == null ? "no wet world" : _world.Edges + " edges pouring, " + _world.Puddles + " puddles"; }
        }

        /// <summary>For the self-test: the world mirrored in the puddles, how often and how dear.</summary>
        /// <summary>The last mirrored picture (for the self-test), or null.</summary>
        internal static RenderTexture MirrorPicture { get { return _mirror == null ? null : _mirror.Picture as RenderTexture; } }

        internal static string MirrorReport
        {
            get
            {
                if (_world == null || !_world.Mirrored) return "puddles are not mirrors (setting off or no wet world)";
                if (_mirror == null) return "no puddle in view yet";
                if (!_world.WaterDrawable) return "the puddle shader does not run on this card";
                return "mirrored " + _mirror.Drawn + " times at " + _mirror.Size + ", last " + _mirror.LastMs.ToString("F2") + " ms, water at " + _world.MirrorHeight.ToString("F2") + " m";
            }
        }

        /// <summary>For the self-test: the puddles nearest the player, where they are on screen and how they lie on the ground.</summary>
        internal static string NearestPuddles { get { return _world == null || FxHost.View == null ? "no wet world" : _world.Nearest(FxHost.View); } }

        /// <summary>For the self-test: water running down the walls.</summary>
        internal static string WallReport { get { return _walls == null || FxHost.View == null ? "no water on walls" : _walls.Report(FxHost.View); } }

        /// <summary>Is there a wet world for feet to splash in (asked before working out where the feet are)?</summary>
        internal static bool Splashy { get { return _world != null && FxHost.View != null; } }

        /// <summary>A foot came down (anyone's): it splashes on open wet ground, more in a puddle.</summary>
        internal static void Step(Vector3 feet)
        {
            if (!Splashy) return;
            if ((feet - FxHost.View.transform.position).sqrMagnitude > 30f * 30f) return;
            _world.Step(feet, FxHost.View.transform.position, Mathf.Max(Amount, _wetness));
        }
        // Split-screen: rain and lens drops of their own for the views of players two to four.
        private static readonly RoofMap[] ExtraRoof = new RoofMap[3];
        private static readonly RainField[] ExtraRain = new RainField[3];
        private static readonly ScreenDrops[] ExtraLens = new ScreenDrops[3];
        private static GameObject _rig;
        private static AudioSource _loop, _thunder;
        private static AudioLowPassFilter _muffle;
        private static Light _lightning;
        private static AudioClip[] _thunderClips;
        private static int _thunderMade;
        private static float _storm, _wetness, _flash, _nextStrike, _flashUntil, _flashSeed;
        private static float _thunderAt = -1f, _thunderLoud;
        private static Vector3 _wind;
        private static int _forMatch = -1;

        internal static void Tick()
        {
            bool storm = Wanted == "storm";
            bool rain = FxHost.InMatch && (storm || Wanted == "rain");
            float dt = Mathf.Min(Time.deltaTime, 0.05f);

            if (FxHost.InMatch && _forMatch != FxHost.MatchSerial)
            {
                // A new map: nothing of the last one may be kept (its materials and lights are gone or reused).
                Shutdown();
                _forMatch = FxHost.MatchSerial;
            }

            Amount = Mathf.MoveTowards(Amount, rain ? 1f : 0f, dt / 6f);
            _storm = Mathf.MoveTowards(_storm, rain && storm ? 1f : 0f, dt / 8f);
            // Surfaces take a while to get wet and much longer to dry.
            _wetness = Mathf.MoveTowards(_wetness, rain ? 1f : 0f, dt / (rain ? 20f : 60f));

            if (!FxHost.InMatch || (Amount <= 0f && _wetness <= 0f))
            {
                if (_rig != null || _wet != null) Shutdown();
                return;
            }

            Camera cam = FxHost.View;
            Vector3 eye = cam.transform.position;
            if (_roof == null) _roof = new RoofMap();
            _roof.Update(eye, 28);
            MeasureSky(eye, dt);
            Gusts();
            Lightning(dt);

            int wanted = DropsFor(KexConfig.RainQuality.Value);
            if (_rain == null || _rainDrops != wanted)
            {
                if (_rain != null) _rain.Destroy();
                _rain = new RainField(_roof, wanted);
                _rainDrops = wanted;
            }
            if (Amount > 0f)
            {
                RainLights.Gather(eye);
                if (On(OffDrops)) _rain.Draw(cam, Amount * Mathf.Lerp(0.7f, 1f, _storm), _wind, _flash, dt);
                if (_world == null) _world = new RainWorld(_roof, at => { if (_rain != null && FxHost.View != null) _rain.Splash(at, FxHost.View.transform.position); });
                Mirror(cam);
                if (On(OffWorld)) _world.Draw(cam, Amount * Mathf.Lerp(0.7f, 1f, _storm), _wetness, _storm, _wind, _flash, dt);
                if (_walls == null) _walls = new WallWater();
                if (On(OffWalls)) _walls.Draw(cam, Amount, _wetness, _flash, dt);
                if (_curtains == null) _curtains = new RainCurtains();
                if (On(OffSheets)) _curtains.Draw(cam, Amount * Mathf.Lerp(0.6f, 1f, _storm), OpenSky, _wind, _flash, dt);
                if (_sky == null) _sky = new Overcast();
                _sky.Update(Amount, _storm, _flash, _wind, dt);
                _sky.Draw(cam);
                if (_bolt != null && _flash > 0.01f)
                {
                    _bolt.Update(eye, _flash);
                    _bolt.Draw(cam);
                }
            }
            else if (_world != null && _wetness > 0.05f)
            {
                // The rain has stopped, but edges still drip and puddles stand for a while.
                Mirror(cam);
                _world.Draw(cam, 0f, _wetness, 0f, _wind, 0f, dt);
                if (_walls != null) _walls.Draw(cam, 0f, _wetness, 0f, dt);
            }
            // The sun is behind the cloud once it has closed, and out again as it opens.
            if (_sky != null) _sky.Sun(cam, Amount > 0.55f);

            if (_wet == null) _wet = new Wetness();
            _wet.Apply(Mathf.Max(Amount, _wetness), _storm, _flash, KexConfig.WetSurfaces.Value);

            if (Amount > 0f)
            {
                // Drawn in LateTick, once the gun's animation has moved its parts for this frame.
                if (_gun == null) _gun = new GunRain();
                _gunRate = Amount * (GunUnderOpenSky ? 1f : OpenSky) * Mathf.Lerp(0.7f, 1f, _storm);
                _gunDt = dt;
                _gunFrame = Time.frameCount;
            }

            _lens = Lens(_lens, cam);
            ExtraViews(dt);
            Sound(eye);
        }

        /// <summary>Puddles are mirrors when the setting says so and the card can draw into a picture; the view's camera carries the hook that draws the mirror.</summary>
        private static void Mirror(Camera cam)
        {
            bool want = KexConfig.PuddleReflections.Value && SystemInfo.supportsRenderTextures && On(OffMirror);
            _world.Mirrored = want;
            if (_mirrorHook != null && (!want || _mirrorHook.gameObject != cam.gameObject))
            {
                Object.Destroy(_mirrorHook);
                _mirrorHook = null;
            }
            if (want && _mirrorHook == null) _mirrorHook = cam.gameObject.AddComponent<PuddleMirrorHook>();
        }

        /// <summary>The view is about to be drawn, moved for this frame: the world mirrored in the puddles is drawn now, for it.</summary>
        internal static void BeforeView(Camera cam)
        {
            if (_world == null || !_world.WantsMirror || cam == null || cam != FxHost.View || !On(OffWorld)) return;
            if (_mirror == null) _mirror = new PuddleMirror();
            // Half the screen's size on high rain detail, a third below it; drawn every second frame,
            // the frame between shows the last picture where it belongs (for the view it was drawn for).
            int divisor = KexConfig.RainQuality.Value >= 2 ? 2 : 3;
            bool fresh = (Time.frameCount & 1) == 0 || _mirror.Drawn == 0;
            if (fresh && !_mirror.Draw(cam, _world.MirrorHeight, divisor, AlsoInMirror)) return;
            _world.ShowMirror(_mirror);
        }

        private static float _gunRate, _gunDt;
        private static int _gunFrame = -1;

        /// <summary>Late in every frame: the rain on the gun, placed on the gun as this frame's animation left it.</summary>
        internal static void LateTick()
        {
            if (_gun == null) return;
            if (_gunFrame == Time.frameCount && FxHost.InMatch && FxHost.View != null && On(OffGun)) _gun.Draw(FxHost.Arms, FxHost.View, _gunRate, _flash, _gunDt);
            else _gun.Rest();
        }

        private static void ExtraViews(float dt)
        {
            for (int i = 0; i < ExtraRain.Length; i++)
            {
                Camera cam = FxHost.ExtraViews[i];
                if (cam == null)
                {
                    if (ExtraRain[i] != null) { ExtraRain[i].Destroy(); ExtraRain[i] = null; ExtraRoof[i] = null; }
                    if (ExtraCurtains[i] != null) { ExtraCurtains[i].Destroy(); ExtraCurtains[i] = null; }
                    ExtraLens[i] = null;
                    continue;
                }
                if (ExtraRain[i] == null)
                {
                    ExtraRoof[i] = new RoofMap();
                    // The low count whatever the setting: three more full fields would cost more than they show in a quarter of the screen.
                    ExtraRain[i] = new RainField(ExtraRoof[i], DropsFor(0));
                }
                ExtraRoof[i].Update(cam.transform.position, 10);
                if (Amount > 0f)
                {
                    ExtraRain[i].Draw(cam, Amount * Mathf.Lerp(0.7f, 1f, _storm), _wind, _flash, dt);
                    if (ExtraCurtains[i] == null) ExtraCurtains[i] = new RainCurtains();
                    ExtraCurtains[i].Draw(cam, Amount * Mathf.Lerp(0.6f, 1f, _storm), OpenSky, _wind, _flash, dt);
                    if (_sky != null) _sky.Draw(cam);
                    if (_bolt != null && _flash > 0.01f) _bolt.Draw(cam);
                }
                ExtraLens[i] = Lens(ExtraLens[i], cam);
            }
        }

        /// <summary>A bullet hit: in the rain every surface holds water, so it throws a splash too.</summary>
        internal static void Splash(Vector3 point, Vector3 normal)
        {
            if (_rain == null || Amount < 0.3f || normal.y < 0.5f || FxHost.View == null) return;
            _rain.Splash(point, FxHost.View.transform.position);
        }

        private static int DropsFor(int quality)
        {
            return quality <= 0 ? 1600 : (quality == 1 ? 3800 : 7000);
        }

        /// <summary>
        /// Five rays up and outwards, one of them each frame: is the player under the sky, half
        /// under it, or indoors?
        /// </summary>
        private static void MeasureSky(Vector3 eye, float dt)
        {
            _skyRay = (_skyRay + 1) % SkyRays.Length;
            RaycastHit roof;
            SkyOpen[_skyRay] = !FxHost.MapRay(eye, SkyRays[_skyRay], 40f, out roof);
            int open = 0;
            for (int i = 0; i < SkyOpen.Length; i++)
                if (SkyOpen[i]) open++;
            OpenSky = Mathf.MoveTowards(OpenSky, open / (float)SkyRays.Length, dt * 2.5f);
        }

        private static readonly bool[] SkyOpen = new bool[5];
        private static int _skyRay;

        private static readonly Vector3[] SkyRays =
        {
            Vector3.up,
            new Vector3(0.45f, 0.9f, 0f).normalized, new Vector3(-0.45f, 0.9f, 0f).normalized,
            new Vector3(0f, 0.9f, 0.45f).normalized, new Vector3(0f, 0.9f, -0.45f).normalized
        };

        private static void Gusts()
        {
            float t = Time.time;
            float strength = Mathf.Lerp(1.2f, 4.5f, _storm) * (0.7f + 0.5f * Mathf.PerlinNoise(t * 0.11f, 3.7f));
            float heading = Mathf.PerlinNoise(t * 0.03f, 9.1f) * 6.2832f * 2f;
            _wind = new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading)) * strength;
        }

        private static void Lightning(float dt)
        {
            float now = Time.time;
            if (_storm < 0.5f)
            {
                _nextStrike = now + Random.Range(8f, 20f);
            }
            else if (now >= _nextStrike)
            {
                _nextStrike = now + Random.Range(11f, 34f);
                _flashUntil = now + Random.Range(0.25f, 0.5f);
                _flashSeed = Random.value * 100f;
                float km = Random.Range(0.3f, 1.6f);
                _thunderAt = now + km * 2.9f;          // sound takes about three seconds a kilometre
                _thunderLoud = Mathf.Lerp(1f, 0.45f, (km - 0.3f) / 1.3f);
                if (FxHost.View != null)
                {
                    if (_bolt == null) _bolt = new Bolt();
                    _bolt.Strike(FxHost.View.transform.position, FxHost.View.transform.forward, FxHost.View.farClipPlane * 0.85f);
                }
            }

            // A strike flickers: two or three pulses, not one flat flash.
            float target = 0f;
            if (now < _flashUntil)
            {
                float left = _flashUntil - now;
                target = Mathf.Clamp01(Mathf.PerlinNoise(now * 38f, _flashSeed) * 1.8f - 0.35f) * Mathf.Clamp01(left * 8f);
            }
            _flash = Mathf.MoveTowards(_flash, target, dt * 14f);

            EnsureRig();
            _lightning.enabled = _flash > 0.01f;
            _lightning.intensity = _flash * 1.6f;

            if (_thunderAt > 0f && now >= _thunderAt)
            {
                _thunderAt = -1f;
                if (_thunderClips != null && _thunderMade > 0)
                    _thunder.PlayOneShot(_thunderClips[Random.Range(0, _thunderMade)], _thunderLoud * Mathf.Clamp01(KexConfig.WeatherVolume.Value));
            }
            // Thunder is long to make (five seconds of sound): one a frame while the storm gathers.
            if (_storm > 0f && _thunderMade < 3)
            {
                if (_thunderClips == null) _thunderClips = new AudioClip[3];
                _thunderClips[_thunderMade] = Procedural.Thunder(11 + _thunderMade * 7);
                _thunderMade++;
            }
        }

        /// <summary>Keeps the drops-on-the-lens effect on <paramref name="cam"/> as the setting asks; returns it (null when off).</summary>
        private static ScreenDrops Lens(ScreenDrops lens, Camera cam)
        {
            bool want = KexConfig.ScreenDrops.Value && SystemInfo.supportsImageEffects;
            if (lens != null && (lens.gameObject != cam.gameObject || !want))
            {
                Object.Destroy(lens);
                lens = null;
            }
            if (!want) return null;
            if (lens == null) lens = cam.gameObject.AddComponent<ScreenDrops>();
            lens.Raining = Amount > 0.05f;
            // Looking up into the rain wets the lens fast; looking down at your feet hardly at all.
            float up = Mathf.Clamp01(cam.transform.forward.y * 0.5f + 0.5f);
            lens.Wet = Amount * OpenSky * Mathf.Lerp(0.6f, 1f, _storm) * Mathf.Lerp(0.3f, 1.45f, up * up);
            // It switches itself off when the lens is dry; rain reaching it switches it back on.
            if (!lens.enabled && lens.Raining && lens.Wet > 0.02f) lens.enabled = true;
            return lens;
        }

        private static void Sound(Vector3 eye)
        {
            EnsureRig();
            _rig.transform.position = eye;
            if (_loop.clip == null)
            {
                _loop.clip = Procedural.RainLoop();
                _loop.loop = true;
            }
            float volume = Amount * Mathf.Lerp(0.3f, 0.75f, OpenSky) * Mathf.Lerp(0.8f, 1f, _storm) * Mathf.Clamp01(KexConfig.WeatherVolume.Value);
            _loop.volume = volume;
            if (volume > 0.005f && !_loop.isPlaying) _loop.Play();
            else if (volume <= 0.005f && _loop.isPlaying) _loop.Stop();
            // Indoors the rain is a dull drumming on the roof.
            _muffle.cutoffFrequency = Mathf.Lerp(1500f, 21000f, OpenSky * OpenSky);
        }

        private static void EnsureRig()
        {
            if (_rig != null) return;
            _rig = new GameObject("CW Kex weather");
            _rig.hideFlags = HideFlags.HideAndDontSave;
            _loop = Flat(_rig.AddComponent<AudioSource>());
            _muffle = _rig.AddComponent<AudioLowPassFilter>();

            var thunder = new GameObject("CW Kex thunder");
            thunder.hideFlags = HideFlags.HideAndDontSave;
            thunder.transform.parent = _rig.transform;
            _thunder = Flat(thunder.AddComponent<AudioSource>());

            var sky = new GameObject(LightningName);
            sky.hideFlags = HideFlags.HideAndDontSave;
            sky.transform.parent = _rig.transform;
            sky.transform.rotation = Quaternion.Euler(62f, 135f, 0f);
            _lightning = sky.AddComponent<Light>();
            _lightning.type = LightType.Directional;
            _lightning.color = new Color(0.82f, 0.88f, 1f);
            _lightning.shadows = LightShadows.None;
            _lightning.intensity = 0f;
            _lightning.enabled = false;
        }

        /// <summary>A sound that is everywhere: not placed in the world.</summary>
        private static AudioSource Flat(AudioSource s)
        {
            s.playOnAwake = false;
#if TYPECHECK
            s.spatialBlend = 0f;
#else
            s.panLevel = 0f;
#endif
            s.dopplerLevel = 0f;
            return s;
        }

        internal static void Shutdown()
        {
            if (_wet != null) _wet.Restore();
            _wet = null;
            if (_rain != null) _rain.Destroy();
            _rain = null;
            if (_world != null) _world.Destroy();
            _world = null;
            if (_lens != null) Object.Destroy(_lens);
            _lens = null;
            if (_gun != null) _gun.Destroy();
            _gun = null;
            GunUnderOpenSky = false;
            if (_sky != null) _sky.Destroy();
            _sky = null;
            if (_curtains != null) _curtains.Destroy();
            _curtains = null;
            if (_bolt != null) _bolt.Destroy();
            _bolt = null;
            if (_mirrorHook != null) Object.Destroy(_mirrorHook);
            _mirrorHook = null;
            if (_mirror != null) _mirror.Destroy();
            _mirror = null;
            if (_walls != null) _walls.Destroy();
            _walls = null;
            for (int i = 0; i < ExtraRain.Length; i++)
            {
                if (ExtraRain[i] != null) ExtraRain[i].Destroy();
                ExtraRain[i] = null;
                ExtraRoof[i] = null;
                if (ExtraLens[i] != null) Object.Destroy(ExtraLens[i]);
                ExtraLens[i] = null;
                if (ExtraCurtains[i] != null) ExtraCurtains[i].Destroy();
                ExtraCurtains[i] = null;
            }
            if (_rig != null) Object.Destroy(_rig);
            _rig = null;
            _loop = _thunder = null;
            _muffle = null;
            _lightning = null;
            if (_roof != null) _roof.Clear();
            Amount = 0f;
            _storm = _wetness = _flash = 0f;
            _thunderAt = -1f;
            _forMatch = -1;
        }
    }
}
