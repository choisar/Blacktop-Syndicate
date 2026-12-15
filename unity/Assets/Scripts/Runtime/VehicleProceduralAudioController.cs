using Blacktop.Core.Physics;
using UnityEngine;

namespace Blacktop.Unity.Runtime
{
    /// <summary>
    /// Fully procedural vehicle audio (engine, gearbox, nitrous, tires, wind) synthesized in OnAudioFilterRead.
    /// The main thread copies primitive values from the sim each frame; the audio thread only reads those primitives.
    /// Presentation-only: no physics is derived or modified here (ARCH-01).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class VehicleProceduralAudioController : MonoBehaviour
    {
        private const float TwoPi = 6.28318530718f;

        public VehicleSimulationBridge bridge;
        public VehicleGadgetController gadgetController;
        public Phase2DomainSessionController domainController;
        [Range(0f, 1f)] public float masterVolume = 0.8f;
        public KeyCode muteKey = KeyCode.U;

        // ---- Main-thread -> audio-thread parameters (primitives only) ----
        private volatile float _rpm = 900f;
        private volatile float _redlineRpm = 7400f;
        private volatile float _load;
        private volatile int _gear = 1;
        private volatile float _speedKph;
        private volatile float _throttle;
        private volatile float _frontSlip;
        private volatile float _rearSlip;
        private volatile bool _nitrous;
        private volatile bool _revLimiter;
        private volatile int _shiftCounter;
        private volatile int _lastShiftDir;
        private volatile bool _grounded = true;
        private volatile bool _muted;
        private volatile float _collisionImpulse;
        private volatile float _harpoonTension01;
        private volatile bool _winchReeling;
        private volatile float _sirenLevel01;
        private volatile bool _warningBeepActive;
        private volatile int _harpoonSnapCounter;
        private volatile float _engineDamage01;
        private volatile int _partDetachCounter;
        private volatile bool _isWrecked;

        // ---- Audio-thread -> main-thread meters ----
        private volatile float _engineLevel;
        private volatile float _skidLevel;
        private volatile float _shiftLevel;

        public bool IsMuted => _muted;
        public float EngineLevel => _engineLevel;
        public float SkidLevel => _skidLevel;
        public float ShiftLevel => _shiftLevel;

        private AudioSource _source;
        private AudioClip _silentClip;
        private float _sampleRate = 48000f;
        private bool _dspReady;
        private bool _wasHarpoonBrokenMain;

        // ---- Audio-thread private DSP state ----
        private float _rpmS = 900f, _loadS, _speedS, _throttleS, _frontS, _rearS, _nitroS, _groundS = 1f, _masterS, _gateS = 1f;
        private float _harpoonTensionS, _winchS, _sirenS, _warnS;
        private float _engineDamageS, _combustionS = 1f;
        private float _phase, _phaseSub, _phaseWhine, _phaseSquealF, _phaseSquealR, _phaseWobble, _phaseLimiter, _phaseFlutter;
        private float _phaseWinch, _phaseHarpoon, _phaseSiren, _phaseSirenLfo, _phaseWarn, _phaseWarnGate;
        private float _phaseMisfire, _phaseCrunchA, _phaseCrunchB;
        private float _dipEnv, _blowEnv, _blipEnv, _shiftMeterEnv, _impactEnv, _snapEnv, _crunchEnv;
        private int _lastShiftSeen;
        private bool _shiftInit;
        private int _lastSnapSeen;
        private bool _snapInit;
        private int _lastPartDetachSeen;
        private bool _partDetachInit;
        private uint _rng = 2463534242u;
        private float _lpIntake, _lpRumble, _lpWind, _lpNitro, _lpImpact;
        private float _impactCooldownRemaining;
        private float _svfScrubLow, _svfScrubBand;
        private float _svfBlowLow, _svfBlowBand;
        private float _svfHissLow, _svfHissBand;
        private float _svfExhaustLow, _svfExhaustBand;
        private float _svfTurboLow, _svfTurboBand;
        private float _svfCrunchLow, _svfCrunchBand;
        private float _phaseBurble;

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            _sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000f;

            // Looping silent clip so the AudioSource stays active and drives OnAudioFilterRead.
            int rate = (int)_sampleRate;
            _silentClip = AudioClip.Create("BlacktopSilentLoop", rate / 4, 1, rate, false);
            _silentClip.SetData(new float[rate / 4], 0);

            _source.clip = _silentClip;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = 1f;
            _source.playOnAwake = false;
            _source.ignoreListenerPause = true;
            _source.bypassEffects = false;
            _source.priority = 0;
            _dspReady = true;
        }

        private void OnEnable()
        {
            if (_source != null && !_source.isPlaying)
                _source.Play();
        }

        private void Start()
        {
            if (!_source.isPlaying)
                _source.Play();
        }

        private void OnDestroy()
        {
            _dspReady = false;
            if (_silentClip != null)
                Destroy(_silentClip);
        }

        private void Update()
        {
            if (Input.GetKeyDown(muteKey))
                _muted = !_muted;

            if (_source != null && !_source.isPlaying && isActiveAndEnabled)
                _source.Play();

            if (gadgetController == null)
                gadgetController = GetComponent<VehicleGadgetController>();
            if (domainController == null)
                domainController = GetComponent<Phase2DomainSessionController>();

            _harpoonTension01 = gadgetController != null ? Mathf.Clamp01(gadgetController.HarpoonTensionNormalized) : 0f;
            _winchReeling = gadgetController != null && gadgetController.IsWinchActive;
            _sirenLevel01 = (domainController != null && domainController.PursuitActive) ? 1f : 0f;
            _warningBeepActive = domainController != null && domainController.HasActiveWarningBeep;

            bool brokenNow = gadgetController != null && gadgetController.IsHarpoonBroken;
            if (brokenNow && !_wasHarpoonBrokenMain)
                _harpoonSnapCounter++;
            _wasHarpoonBrokenMain = brokenNow;

            if (bridge == null || bridge.Simulation == null)
                return;

            VehicleSimulation sim = bridge.Simulation;
            VehiclePhysicalState s = sim.CurrentState;
            VehicleInputFrame input = sim.LastInput;

            _rpm = (float)s.Powertrain.EngineRpm;
            _redlineRpm = (float)sim.Spec.RedlineRpm;
            _load = (float)s.Powertrain.EngineLoadNormalized;
            _gear = s.Powertrain.CurrentGear;
            _speedKph = (float)s.SpeedKph;
            _throttle = (float)input.Throttle;
            _nitrous = s.Powertrain.IsNitrousActive;
            _revLimiter = s.Powertrain.IsRevLimiterActive;
            _shiftCounter = s.Powertrain.ShiftEventCounter;
            _lastShiftDir = s.Powertrain.LastShiftDirection;

            float fl = s.FrontLeft.IsGrounded ? (float)s.FrontLeft.TireSlipIntensityNormalized : 0f;
            float fr = s.FrontRight.IsGrounded ? (float)s.FrontRight.TireSlipIntensityNormalized : 0f;
            float rl = s.RearLeft.IsGrounded ? (float)s.RearLeft.TireSlipIntensityNormalized : 0f;
            float rr = s.RearRight.IsGrounded ? (float)s.RearRight.TireSlipIntensityNormalized : 0f;
            _frontSlip = Mathf.Clamp01(Mathf.Max(fl, fr));
            _rearSlip = Mathf.Clamp01(Mathf.Max(rl, rr));
            _grounded = s.FrontLeft.IsGrounded || s.FrontRight.IsGrounded || s.RearLeft.IsGrounded || s.RearRight.IsGrounded;
            _collisionImpulse = (float)s.LastCollisionImpulseNewtonSec;
            _engineDamage01 = (float)s.Damage.EngineDamage;
            _partDetachCounter = s.Damage.PartDetachmentEventCounter;
            _isWrecked = s.Damage.IsWrecked;
        }

        // ------------------------------------------------------------------------------------
        // Audio thread
        // ------------------------------------------------------------------------------------
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_dspReady || channels <= 0)
                return;

            float sr = _sampleRate;
            float invSr = 1f / sr;

            float tRpm = _rpm;
            float redline = Mathf.Max(1000f, _redlineRpm);
            float tLoad = _load;
            int gear = _gear;
            float tSpeed = _speedKph;
            float tThrottle = _throttle;
            float tFront = _frontSlip;
            float tRear = _rearSlip;
            float tNitro = _nitrous ? 1f : 0f;
            bool limiter = _revLimiter;
            bool grounded = _grounded;
            float tMaster = _muted ? 0f : masterVolume;
            int shiftCounter = _shiftCounter;
            int shiftDir = _lastShiftDir;
            float tHarpoonTension = _harpoonTension01;
            float tWinch = _winchReeling ? 1f : 0f;
            float tSiren = _sirenLevel01;
            float tWarn = _warningBeepActive ? 1f : 0f;
            int snapCounter = _harpoonSnapCounter;
            float tEngineDamage = Mathf.Clamp01(_engineDamage01);
            int partDetachCounter = _partDetachCounter;
            bool isWrecked = _isWrecked;

            if (!_shiftInit)
            {
                _lastShiftSeen = shiftCounter;
                _shiftInit = true;
            }
            else if (shiftCounter != _lastShiftSeen)
            {
                _lastShiftSeen = shiftCounter;
                _shiftMeterEnv = 1f;
                _dipEnv = 1f;
                if (shiftDir > 0 && gear >= 2)
                    _blowEnv = 1f;
                else if (shiftDir < 0 && gear >= 1)
                    _blipEnv = 1f;
            }

            if (!_snapInit)
            {
                _lastSnapSeen = snapCounter;
                _snapInit = true;
            }
            else if (snapCounter != _lastSnapSeen)
            {
                _lastSnapSeen = snapCounter;
                _snapEnv = 1f;
            }

            if (!_partDetachInit)
            {
                _lastPartDetachSeen = partDetachCounter;
                _partDetachInit = true;
            }
            else if (partDetachCounter != _lastPartDetachSeen)
            {
                bool incremented = partDetachCounter > _lastPartDetachSeen;
                _lastPartDetachSeen = partDetachCounter;
                if (incremented)
                    _crunchEnv = 1f;
            }

            float aFast = Coef(0.004f, invSr);
            float aCombustion = Coef(0.002f, invSr);
            float aRpm = Coef(0.035f, invSr);
            float aLoad = Coef(0.07f, invSr);
            float aSpeed = Coef(0.12f, invSr);
            float aThr = Coef(0.05f, invSr);
            float aSlip = Coef(0.05f, invSr);
            float aNitro = Coef(0.10f, invSr);
            float aGround = Coef(0.04f, invSr);
            float aMaster = Coef(0.06f, invSr);
            float dipDecay = Mathf.Exp(-invSr / 0.20f);
            float blowDecay = Mathf.Exp(-invSr / 0.38f);
            float blipDecay = Mathf.Exp(-invSr / 0.16f);
            float meterDecay = Mathf.Exp(-invSr / 0.25f);
            float impactDecay = Mathf.Exp(-invSr / 0.14f);
            float snapDecay = Mathf.Exp(-invSr / 0.08f);
            float crunchDecay = Mathf.Exp(-invSr / 0.19f);

            int frames = data.Length / channels;
            float impulseNow = _collisionImpulse;
            _impactCooldownRemaining = Mathf.Max(0f, _impactCooldownRemaining - frames * invSr);
            if (impulseNow > 1200f && _impactCooldownRemaining <= 0f)
            {
                _impactEnv = Mathf.Clamp01(impulseNow / 9000f);
                _impactCooldownRemaining = 0.18f;
            }

            float gearBright = gear >= 1 ? 0.75f + 0.06f * Mathf.Min(gear, 6) : 0.7f;

            float peakEngine = 0f;
            float peakSkid = 0f;

            for (int n = 0; n < frames; n++)
            {
                _rpmS += (tRpm - _rpmS) * aRpm;
                _loadS += (tLoad - _loadS) * aLoad;
                _speedS += (tSpeed - _speedS) * aSpeed;
                _throttleS += (tThrottle - _throttleS) * aThr;
                _frontS += (tFront - _frontS) * aSlip;
                _rearS += (tRear - _rearS) * aSlip;
                _nitroS += (tNitro - _nitroS) * aNitro;
                _groundS += ((grounded ? 1f : 0f) - _groundS) * aGround;
                _masterS += (tMaster - _masterS) * aMaster;
                _harpoonTensionS += (tHarpoonTension - _harpoonTensionS) * aFast;
                _winchS += (tWinch - _winchS) * aLoad;
                _sirenS += (tSiren - _sirenS) * aLoad;
                _warnS += (tWarn - _warnS) * aFast;
                _engineDamageS += (tEngineDamage - _engineDamageS) * aLoad;
                _combustionS += ((isWrecked ? 0f : 1f) - _combustionS) * aCombustion;
                if (isWrecked && _combustionS < 0.0005f) _combustionS = 0f;

                _dipEnv *= dipDecay;
                _blowEnv *= blowDecay;
                _blipEnv *= blipDecay;
                _shiftMeterEnv *= meterDecay;
                _impactEnv *= impactDecay;
                _snapEnv *= snapDecay;
                _crunchEnv *= crunchDecay;

                float noise = NextNoise();

                // ---------------- Engine ----------------
                float rpmNorm = Mathf.Clamp01(_rpmS / redline);
                float dmgSev = _engineDamageS > 0.45f ? Mathf.Clamp01((_engineDamageS - 0.45f) / 0.55f) : 0f;
                float misfireGate = 1f;
                float sputterPop = 0f;
                float misfireWindow = 0f;
                if (tEngineDamage > 0.45f && dmgSev > 0.001f && !isWrecked)
                {
                    _phaseMisfire += (7.5f + 13.5f * rpmNorm) * invSr;
                    if (_phaseMisfire >= 1f) _phaseMisfire -= 1f;
                    misfireWindow = (_phaseMisfire < (0.18f + 0.24f * dmgSev) || (_phaseMisfire > 0.62f && _phaseMisfire < (0.68f + 0.12f * dmgSev))) ? 1f : 0f;
                    misfireGate = 1f - misfireWindow * (0.78f * dmgSev);
                    if (_phaseMisfire < 0.05f || (_phaseMisfire > 0.62f && _phaseMisfire < 0.66f))
                        sputterPop = _lpIntake * dmgSev * 0.24f;
                }

                float f0 = _rpmS / 60f * 3f * (1f + 0.10f * _blipEnv) * (1f - 0.06f * dmgSev * misfireWindow);
                float inc = f0 * invSr;
                _phase += inc; if (_phase >= 1f) _phase -= 1f;
                _phaseSub += inc * 0.5f; if (_phaseSub >= 1f) _phaseSub -= 1f;

                float p = _phase * TwoPi;
                float wave =
                    Mathf.Sin(p)
                    + 0.55f * Mathf.Sin(2f * p + 0.4f)
                    + 0.35f * gearBright * Mathf.Sin(3f * p + 1.1f)
                    + 0.18f * gearBright * Mathf.Sin(5f * p + 0.7f)
                    + 0.45f * Mathf.Sin(_phaseSub * TwoPi);

                float drive = 0.7f + _loadS * 3.2f;
                wave = Tanh(wave * drive) / Tanh(drive + 0.6f);

                _lpIntake += (noise - _lpIntake) * 0.18f;
                float intake = _lpIntake * (0.05f + 0.30f * _loadS) * (0.4f + rpmNorm);

                // Rev limiter fuel-cut stutter
                if (limiter)
                {
                    _phaseLimiter += 15f * invSr; if (_phaseLimiter >= 1f) _phaseLimiter -= 1f;
                }
                float gateTarget = (limiter && _phaseLimiter < 0.5f) ? 0.18f : 1f;
                _gateS += (gateTarget - _gateS) * aFast;

                float engineGain = 0.30f * (0.50f + 0.50f * _loadS) * (1f - 0.55f * _dipEnv) * _gateS;
                float engineBody = (wave + intake) * engineGain * (0.55f + 0.45f * rpmNorm);

                // Exhaust resonance formant (220..420 Hz chesty growl) + overrun burble on throttle lift + turbo spool whistle
                float exhaustFreq = 215f + 205f * rpmNorm;
                float exhaustRes = Svf(ref _svfExhaustLow, ref _svfExhaustBand, wave + 0.35f * intake, exhaustFreq, 0.48f, invSr)
                    * (0.14f + 0.22f * _loadS) * _gateS;

                float overrunBurble = 0f;
                if (_throttleS < 0.08f && _rpmS > 3600f && gear >= 1)
                {
                    _phaseBurble += 24f * invSr; if (_phaseBurble >= 1f) _phaseBurble -= 1f;
                    float popGate = _phaseBurble < 0.28f ? 1f : 0f;
                    float popFactor = Mathf.Clamp01((_rpmS - 3600f) / 3000f);
                    overrunBurble = _lpIntake * popGate * popFactor * 0.14f;
                }

                float turboFreq = 1800f + 3000f * Mathf.Clamp01(_loadS * 0.7f + rpmNorm * 0.3f);
                float turboSpool = Svf(ref _svfTurboLow, ref _svfTurboBand, noise, turboFreq, 0.16f, invSr)
                    * (_loadS * rpmNorm) * 0.035f;

                float engine = (engineBody * misfireGate + exhaustRes * misfireGate + overrunBurble + turboSpool + sputterPop) * _combustionS;

                // Gearbox whine by speed
                float whine = 0f;
                if (gear != 0)
                {
                    float wf = 240f + _speedS * 6.2f;
                    _phaseWhine += wf * invSr; if (_phaseWhine >= 1f) _phaseWhine -= 1f;
                    float wAmp = 0.028f * Mathf.Clamp01(_speedS / 110f) * (0.35f + 0.65f * _throttleS);
                    if (gear < 0) wAmp *= 1.8f; // reverse gears whine louder
                    whine = (Mathf.Sin(_phaseWhine * TwoPi) + 0.3f * Mathf.Sin(_phaseWhine * TwoPi * 2f)) * wAmp;
                }

                // Nitrous roar
                float nitro = 0f;
                if (_nitroS > 0.001f)
                {
                    _lpNitro += (noise - _lpNitro) * 0.12f;
                    float hiss = Svf(ref _svfHissLow, ref _svfHissBand, noise, 3600f, 0.35f, invSr);
                    nitro = (_lpNitro * 0.55f + hiss * 0.05f + Mathf.Sin(_phase * TwoPi * 0.5f) * 0.05f) * _nitroS * _combustionS;
                }

                // Blow-off flutter after upshift
                float blow = 0f;
                if (_blowEnv > 0.002f)
                {
                    _phaseFlutter += 21f * invSr; if (_phaseFlutter >= 1f) _phaseFlutter -= 1f;
                    float flutter = 0.35f + 0.65f * Mathf.Max(0f, Mathf.Sin(_phaseFlutter * TwoPi));
                    float bo = Svf(ref _svfBlowLow, ref _svfBlowBand, noise, 2300f, 0.45f, invSr);
                    blow = bo * flutter * _blowEnv * 0.30f * _combustionS;
                }

                // ---------------- Tires ----------------
                float moving = Mathf.Clamp01(Mathf.Max((_speedS - 1.5f) / 6f, Mathf.Max(_frontS, _rearS) * 1.5f)) * _groundS;

                _lpRumble += (noise - _lpRumble) * 0.020f;
                float rumbleAmp = Mathf.Pow(Mathf.Clamp01(_speedS / 170f), 0.8f) * 0.70f * _groundS;
                float rumble = _lpRumble * rumbleAmp;

                float maxSlip = Mathf.Max(_frontS, _rearS);
                float scrubAmt = Smooth01((maxSlip - 0.15f) / 0.65f) * moving;
                float scrub = 0f;
                if (scrubAmt > 0.001f)
                    scrub = Svf(ref _svfScrubLow, ref _svfScrubBand, noise, 780f, 0.30f, invSr) * scrubAmt * 0.22f;

                _phaseWobble += 6.5f * invSr; if (_phaseWobble >= 1f) _phaseWobble -= 1f;
                float wobble = Mathf.Sin(_phaseWobble * TwoPi);

                float squealF = Smooth01((_frontS - 0.35f) / 0.55f) * moving;
                float squealR = Smooth01((_rearS - 0.35f) / 0.55f) * moving;
                float squeal = 0f;
                if (squealF > 0.001f)
                {
                    _phaseSquealF += (1350f + 55f * wobble + 160f * _frontS) * invSr; if (_phaseSquealF >= 1f) _phaseSquealF -= 1f;
                    squeal += (Mathf.Sin(_phaseSquealF * TwoPi) + 0.35f * Mathf.Sin(_phaseSquealF * TwoPi * 2f)) * squealF * (0.9f + 0.1f * wobble) * 0.075f;
                }
                if (squealR > 0.001f)
                {
                    _phaseSquealR += (1160f + 48f * Mathf.Sin(_phaseWobble * TwoPi * 1.37f) + 140f * _rearS) * invSr; if (_phaseSquealR >= 1f) _phaseSquealR -= 1f;
                    squeal += (Mathf.Sin(_phaseSquealR * TwoPi) + 0.35f * Mathf.Sin(_phaseSquealR * TwoPi * 2f)) * squealR * (0.9f + 0.1f * wobble) * 0.075f;
                }

                // ---------------- Wind ----------------
                float wind = 0f;
                float windAmt = Mathf.Clamp01((_speedS - 90f) / 150f);
                if (windAmt > 0.001f)
                {
                    float wc = 0.04f + 0.22f * windAmt;
                    _lpWind += (noise - _lpWind) * wc;
                    wind = _lpWind * windAmt * 0.55f;
                }

                float impactThud = 0f;
                if (_impactEnv > 0.002f)
                {
                    _lpImpact += (noise - _lpImpact) * 0.04f;
                    impactThud = _lpImpact * _impactEnv * 0.85f;
                }

                // ---------------- Phase 2 Tactical & Domain Audio Layers ----------------
                float winchHum = 0f;
                if (_winchS > 0.002f)
                {
                    _phaseWinch += 148f * invSr;
                    if (_phaseWinch >= 1f) _phaseWinch -= 1f;
                    winchHum = (0.65f * Mathf.Sin(_phaseWinch * TwoPi)
                        + 0.25f * Mathf.Sin(_phaseWinch * TwoPi * 2f)
                        + 0.10f * Mathf.Sin(_phaseWinch * TwoPi * 4f)) * _winchS * 0.065f;
                }

                float harpoonWhine = 0f;
                if (_harpoonTensionS > 0.02f)
                {
                    float harpoonFreq = 340f + 580f * _harpoonTensionS;
                    _phaseHarpoon += harpoonFreq * invSr;
                    if (_phaseHarpoon >= 1f) _phaseHarpoon -= 1f;
                    harpoonWhine = (0.75f * Mathf.Sin(_phaseHarpoon * TwoPi)
                        + 0.25f * Mathf.Sin(_phaseHarpoon * TwoPi * 2f)) * (_harpoonTensionS * _harpoonTensionS) * 0.075f;
                }

                float harpoonSnap = _snapEnv > 0.002f ? noise * _snapEnv * 0.35f : 0f;

                float policeSiren = 0f;
                if (_sirenS > 0.002f)
                {
                    _phaseSirenLfo += 1.55f * invSr;
                    if (_phaseSirenLfo >= 1f) _phaseSirenLfo -= 1f;
                    float sirenFreq = _phaseSirenLfo < 0.5f ? 780f : 585f;
                    _phaseSiren += sirenFreq * invSr;
                    if (_phaseSiren >= 1f) _phaseSiren -= 1f;
                    float sirenTone = Mathf.Sin(_phaseSiren * TwoPi) + 0.18f * Mathf.Sin(_phaseSiren * TwoPi * 3f);
                    policeSiren = sirenTone * 0.08f * _sirenS;
                }

                float warningChirp = 0f;
                if (_warnS > 0.002f)
                {
                    _phaseWarnGate += 2.0f * invSr;
                    if (_phaseWarnGate >= 1f) _phaseWarnGate -= 1f;
                    _phaseWarn += 1480f * invSr;
                    if (_phaseWarn >= 1f) _phaseWarn -= 1f;
                    float chirpGate = (_phaseWarnGate < 0.14f || (_phaseWarnGate >= 0.22f && _phaseWarnGate < 0.36f)) ? 1f : 0f;
                    warningChirp = Mathf.Sin(_phaseWarn * TwoPi) * chirpGate * _warnS * 0.06f;
                }

                float crunchShatter = 0f;
                if (_crunchEnv > 0.002f)
                {
                    _phaseCrunchA += 680f * invSr; if (_phaseCrunchA >= 1f) _phaseCrunchA -= 1f;
                    _phaseCrunchB += 1190f * invSr; if (_phaseCrunchB >= 1f) _phaseCrunchB -= 1f;
                    float metallicClang = (Mathf.Sin(_phaseCrunchA * TwoPi) * 0.55f + Mathf.Sin(_phaseCrunchB * TwoPi) * 0.45f)
                        * (_crunchEnv * _crunchEnv);
                    float shatterNoise = Svf(ref _svfCrunchLow, ref _svfCrunchBand, noise, 2900f, 0.28f, invSr);
                    crunchShatter = (metallicClang * 0.34f + shatterNoise * 0.42f + noise * 0.16f) * _crunchEnv * 0.65f;
                }

                float tireSum = rumble + scrub + squeal;
                float mix = engine + whine + nitro + blow + tireSum + wind + impactThud + crunchShatter
                    + winchHum + harpoonWhine + harpoonSnap + policeSiren + warningChirp;

                float outS = Tanh(mix * _masterS * 1.1f);
                if (outS > 1f) outS = 1f; else if (outS < -1f) outS = -1f;

                float ae = Mathf.Abs((engine + whine + nitro + blow) * _masterS);
                if (ae > peakEngine) peakEngine = ae;
                float asd = Mathf.Abs((scrub + squeal) * _masterS);
                if (asd > peakSkid) peakSkid = asd;

                int idx = n * channels;
                for (int c = 0; c < channels; c++)
                    data[idx + c] = outS;
            }

            // Publish meters (normalized rough 0..1 range)
            _engineLevel = Mathf.Clamp01(peakEngine * 2.4f);
            _skidLevel = Mathf.Clamp01(peakSkid * 5f);
            _shiftLevel = Mathf.Clamp01(_shiftMeterEnv);
        }

        private static float Coef(float tauSeconds, float invSr) => 1f - Mathf.Exp(-invSr / tauSeconds);

        private static float Smooth01(float x)
        {
            x = x < 0f ? 0f : (x > 1f ? 1f : x);
            return x * x * (3f - 2f * x);
        }

        private static float Tanh(float x)
        {
            if (x > 3f) x = 3f; else if (x < -3f) x = -3f;
            float x2 = x * x;
            return x * (27f + x2) / (27f + 9f * x2);
        }

        private float NextNoise()
        {
            _rng ^= _rng << 13;
            _rng ^= _rng >> 17;
            _rng ^= _rng << 5;
            return (_rng & 0xFFFFFF) / 8388608f - 1f;
        }

        // Chamberlin state-variable band-pass.
        private static float Svf(ref float low, ref float band, float input, float cutoffHz, float damping, float invSr)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * cutoffHz * invSr);
            low += f * band;
            float high = input - low - damping * band;
            band += f * high;
            if (low > 4f) low = 4f; else if (low < -4f) low = -4f;
            if (band > 4f) band = 4f; else if (band < -4f) band = -4f;
            return band;
        }
    }
}
