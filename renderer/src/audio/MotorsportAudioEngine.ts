import type { CarPoseDto } from "../types";
import { buildCombustionBuffers, COMBUSTION_SPECS, type EngineBufferPair } from "./CombustionBufferSynth";

/**
 * Multi-layer motorsport audio engine powered by physical seamless combustion-loop buffers
 * (On-Load roar + Off-Throttle overrun crossfade, RPM-tracked playbackRate, sequential gear-shift pops)
 * with extensible CC0 external WAV/OGG loop support AND preserved tactile kerb rumble + tyre skid + gravel SFX.
 */
export class MotorsportAudioEngine {
  private ctx: AudioContext | null = null;
  private masterGain: GainNode | null = null;

  // Dual crossfaded combustion-loop sources (On-Load & Off-Throttle Overrun)
  private engineBus: GainNode | null = null;
  private onLoadSrc: AudioBufferSourceNode | null = null;
  private offLoadSrc: AudioBufferSourceNode | null = null;
  private onLoadGain: GainNode | null = null;
  private offLoadGain: GainNode | null = null;
  private exhaustFilter: BiquadFilterNode | null = null;
  private chestShelf: BiquadFilterNode | null = null;

  // Preserved surface & tyre SFX channels (kerb rumble, rubber skid, gravel/grass crunch)
  private noiseBuffer: AudioBuffer | null = null;
  private tyreGain: GainNode | null = null;
  private tyreBodyFilter: BiquadFilterNode | null = null;
  private tyreSquealFilter: BiquadFilterNode | null = null;
  private tyreSquealGain: GainNode | null = null;
  private kerbGain: GainNode | null = null;
  private kerbOsc: OscillatorNode | null = null;
  private kerbSubOsc: OscillatorNode | null = null;
  private gravelGain: GainNode | null = null;

  private readonly bufferCache = new Map<string, EngineBufferPair>();
  private enabled = true;
  private volume = 0.58;
  private activeProfileId = "";
  private lastGear = 1;
  private shiftCutUntil = 0;
  private rpmBlipBoost = 0;

  public setConfig(enabled: boolean, volume: number): void {
    this.enabled = enabled;
    this.volume = Math.max(0, Math.min(1, volume));
    if (!this.enabled) {
      this.silence();
    } else if (this.ctx && this.ctx.state === "suspended") {
      void this.ctx.resume();
    }
  }

  public unlock(): void {
    if (!this.enabled) return;
    this.ensureGraph();
    if (this.ctx && this.ctx.state === "suspended") {
      void this.ctx.resume();
    }
  }

  /**
   * Optional hook for loading external CC0 WAV/OGG engine loops from assets/packs/<pack-id>/audio/.
   * Seamlessly replaces the procedural combustion loop for that vehicle profile when present.
   */
  public async loadExternalLoops(profileId: string, onLoadUrl: string, offLoadUrl?: string): Promise<boolean> {
    this.ensureGraph();
    if (!this.ctx) return false;
    try {
      const resOn = await fetch(onLoadUrl);
      if (!resOn.ok) return false;
      const onBuf = await this.ctx.decodeAudioData(await resOn.arrayBuffer());
      let offBuf = onBuf;
      if (offLoadUrl) {
        const resOff = await fetch(offLoadUrl);
        if (resOff.ok) offBuf = await this.ctx.decodeAudioData(await resOff.arrayBuffer());
      }
      this.bufferCache.set(profileId, { onLoad: onBuf, offLoad: offBuf });
      if (this.activeProfileId === profileId) {
        this.mountProfileLoops(profileId);
      }
      return true;
    } catch {
      return false;
    }
  }

  public update(car: CarPoseDto | null, isRunning: boolean): void {
    if (!this.enabled || !isRunning || !car) {
      this.silence();
      return;
    }

    this.ensureGraph();
    if (!this.ctx || !this.masterGain || !this.engineBus || !this.onLoadGain || !this.offLoadGain || !this.exhaustFilter || !this.chestShelf) {
      return;
    }

    if (this.ctx.state === "suspended") {
      void this.ctx.resume();
    }

    const now = this.ctx.currentTime;
    const profileId = car.vehicleProfileId || "openwheel-formula";
    const spec = COMBUSTION_SPECS[profileId] ?? COMBUSTION_SPECS["openwheel-formula"]!;

    if (this.activeProfileId !== profileId || !this.onLoadSrc || !this.offLoadSrc) {
      this.mountProfileLoops(profileId);
      this.activeProfileId = profileId;
      this.lastGear = car.gear;
    }

    // Sequential gear-shift acoustic transient: crisp upshift cut-pop or downshift rev-match blip!
    if (car.gear !== this.lastGear) {
      const isDownshift = car.gear < this.lastGear;
      this.shiftCutUntil = now + (isDownshift ? 0.045 : 0.065);
      if (isDownshift) {
        this.rpmBlipBoost = 0.16;
        this.triggerExhaustPop(now, 0.24);
      } else {
        this.triggerExhaustPop(now + 0.035, 0.16);
      }
      this.lastGear = car.gear;
    }

    this.rpmBlipBoost *= 0.80;

    const rpm = Math.max(spec.idleRpm * 0.85, car.engineRpm || spec.idleRpm);
    const rpmNorm = Math.max(0, Math.min(1.1, (rpm - spec.idleRpm) / Math.max(1000, spec.redlineRpm - spec.idleRpm)));
    const targetRate = Math.max(0.28, Math.min(2.25, (rpm / spec.baseRpm) * (1.0 + this.rpmBlipBoost)));
    const throttle = Math.max(0, Math.min(1, car.throttle));
    const inShiftCut = now < this.shiftCutUntil;

    // Smooth RPM pitch tracking on both On-Load and Off-Throttle combustion loops
    const tau = 0.035;
    this.onLoadSrc?.playbackRate.setTargetAtTime(targetRate, now, tau);
    this.offLoadSrc?.playbackRate.setTargetAtTime(targetRate * 0.99, now, tau);

    // Organic crossfade between roaring On-Load exhaust and hollow Off-Throttle overrun/decel
    const onWeight = 0.18 + 0.82 * throttle;
    const offWeight = 0.68 * (1.0 - throttle) + 0.14;
    this.onLoadGain.gain.setTargetAtTime(inShiftCut ? onWeight * 0.22 : onWeight, now, 0.03);
    this.offLoadGain.gain.setTargetAtTime(offWeight, now, 0.035);

    // Dynamic exhaust cabinet filter opens up naturally under throttle + high RPM
    const cutoff = spec.toneIdleHz + (spec.toneLoadHz - spec.toneIdleHz) * (0.38 * rpmNorm + 0.62 * throttle);
    this.exhaustFilter.frequency.setTargetAtTime(cutoff, now, 0.04);

    // Master engine presence
    const engineVol = (0.44 + 0.42 * throttle + 0.14 * rpmNorm) * 0.56;
    this.engineBus.gain.setTargetAtTime(engineVol, now, 0.03);
    this.masterGain.gain.setTargetAtTime(this.volume, now, 0.04);

    // --- PRESERVED & REFINED TYRE SKID / SCRUB SFX ---
    if (this.tyreGain && this.tyreBodyFilter && this.tyreSquealGain && this.tyreSquealFilter) {
      const slipDrive = car.isSlipping
        ? 0.92
        : Math.max(0, (car.tyreUtilization - 0.78) / 0.22);
      const speedFactor = Math.min(1, car.speedMps / 16);
      const skid = Math.min(1, slipDrive) * speedFactor;

      this.tyreGain.gain.setTargetAtTime(skid * 0.24, now, 0.04);
      this.tyreBodyFilter.frequency.setTargetAtTime(640 + skid * 280 + Math.min(220, car.speedMps * 3), now, 0.05);

      // Secondary crisp rubber howl layer when genuinely slipping hard
      const squealAmt = car.isSlipping ? Math.min(1, skid * 1.15) : Math.max(0, (skid - 0.55) * 1.4);
      this.tyreSquealGain.gain.setTargetAtTime(squealAmt * 0.13, now, 0.04);
      this.tyreSquealFilter.frequency.setTargetAtTime(1240 + squealAmt * 420, now, 0.05);
    }

    // --- PRESERVED & REFINED KERB RUMBLE SFX ---
    if (this.kerbGain && this.kerbOsc && this.kerbSubOsc) {
      const onKerb = car.surface === "Kerb" && car.speedMps > 4.5;
      const rumbleHz = 34 + Math.min(58, car.speedMps * 0.95);
      this.kerbOsc.frequency.setTargetAtTime(rumbleHz, now, 0.025);
      this.kerbSubOsc.frequency.setTargetAtTime(rumbleHz * 0.5, now, 0.025);
      this.kerbGain.gain.setTargetAtTime(onKerb ? 0.30 : 0.0, now, 0.018);
    }

    // --- PRESERVED GRAVEL / GRASS OFF-TRACK CRUNCH SFX ---
    if (this.gravelGain) {
      const offTrack = (car.surface === "Gravel" || car.surface === "Grass") && car.speedMps > 3;
      const lvl = car.surface === "Gravel" ? 0.30 : 0.15;
      this.gravelGain.gain.setTargetAtTime(offTrack ? lvl * Math.min(1, car.speedMps / 20) : 0.0, now, 0.035);
    }
  }

  public silence(): void {
    if (!this.ctx || !this.masterGain) return;
    const now = this.ctx.currentTime;
    this.masterGain.gain.setTargetAtTime(0, now, 0.04);
    this.tyreGain?.gain.setTargetAtTime(0, now, 0.03);
    this.tyreSquealGain?.gain.setTargetAtTime(0, now, 0.03);
    this.kerbGain?.gain.setTargetAtTime(0, now, 0.02);
    this.gravelGain?.gain.setTargetAtTime(0, now, 0.03);
  }

  public dispose(): void {
    this.silence();
    this.stopEngineLoops();
    if (this.ctx) {
      void this.ctx.close();
      this.ctx = null;
    }
    this.bufferCache.clear();
    this.masterGain = null;
    this.engineBus = null;
    this.onLoadGain = null;
    this.offLoadGain = null;
    this.exhaustFilter = null;
    this.chestShelf = null;
    this.noiseBuffer = null;
    this.tyreGain = null;
    this.tyreBodyFilter = null;
    this.tyreSquealFilter = null;
    this.tyreSquealGain = null;
    this.kerbGain = null;
    this.kerbOsc = null;
    this.kerbSubOsc = null;
    this.gravelGain = null;
    this.activeProfileId = "";
  }

  private ensureGraph(): void {
    if (this.ctx) return;
    const AudioCtx = window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) return;

    const ctx = new AudioCtx();
    this.ctx = ctx;

    const master = ctx.createGain();
    master.gain.value = 0;
    master.connect(ctx.destination);
    this.masterGain = master;

    // Engine bus -> chest low-shelf -> warm exhaust lowpass -> master
    const engineBus = ctx.createGain();
    engineBus.gain.value = 0;
    engineBus.connect(master);
    this.engineBus = engineBus;

    const chestShelf = ctx.createBiquadFilter();
    chestShelf.type = "lowshelf";
    chestShelf.frequency.value = 150;
    chestShelf.gain.value = 7.5;
    chestShelf.connect(engineBus);
    this.chestShelf = chestShelf;

    const exhaustFilter = ctx.createBiquadFilter();
    exhaustFilter.type = "lowpass";
    exhaustFilter.frequency.value = 850;
    exhaustFilter.Q.value = 1.1;
    exhaustFilter.connect(chestShelf);
    this.exhaustFilter = exhaustFilter;

    const onLoadGain = ctx.createGain();
    onLoadGain.gain.value = 0.5;
    onLoadGain.connect(exhaustFilter);
    this.onLoadGain = onLoadGain;

    const offLoadGain = ctx.createGain();
    offLoadGain.gain.value = 0.3;
    offLoadGain.connect(exhaustFilter);
    this.offLoadGain = offLoadGain;

    // Shared warm pink-ish noise buffer for tyre skid, gravel crunch, and gear-shift exhaust pops
    const noiseBuf = ctx.createBuffer(1, ctx.sampleRate * 2, ctx.sampleRate);
    const data = noiseBuf.getChannelData(0);
    let b0 = 0;
    let b1 = 0;
    let b2 = 0;
    for (let i = 0; i < data.length; i++) {
      const white = Math.random() * 2 - 1;
      b0 = 0.997 * b0 + white * 0.029;
      b1 = 0.985 * b1 + white * 0.032;
      b2 = 0.950 * b2 + white * 0.048;
      data[i] = Math.max(-1, Math.min(1, (b0 + b1 + b2 + white * 0.22) * 1.35));
    }
    this.noiseBuffer = noiseBuf;

    // Tyre scrub body layer
    const tyreNoise = ctx.createBufferSource();
    tyreNoise.buffer = noiseBuf;
    tyreNoise.loop = true;
    const tyreBodyFilter = ctx.createBiquadFilter();
    tyreBodyFilter.type = "bandpass";
    tyreBodyFilter.frequency.value = 740;
    tyreBodyFilter.Q.value = 2.8;
    const tyreGain = ctx.createGain();
    tyreGain.gain.value = 0;
    tyreNoise.connect(tyreBodyFilter);
    tyreBodyFilter.connect(tyreGain);
    tyreGain.connect(master);
    tyreNoise.start();
    this.tyreBodyFilter = tyreBodyFilter;
    this.tyreGain = tyreGain;

    // Tyre slip rubber howl layer
    const tyreSquealNoise = ctx.createBufferSource();
    tyreSquealNoise.buffer = noiseBuf;
    tyreSquealNoise.loop = true;
    const tyreSquealFilter = ctx.createBiquadFilter();
    tyreSquealFilter.type = "bandpass";
    tyreSquealFilter.frequency.value = 1350;
    tyreSquealFilter.Q.value = 6.5;
    const tyreSquealGain = ctx.createGain();
    tyreSquealGain.gain.value = 0;
    tyreSquealNoise.connect(tyreSquealFilter);
    tyreSquealFilter.connect(tyreSquealGain);
    tyreSquealGain.connect(master);
    tyreSquealNoise.start();
    this.tyreSquealFilter = tyreSquealFilter;
    this.tyreSquealGain = tyreSquealGain;

    // Gravel / grass crunch
    const gravelNoise = ctx.createBufferSource();
    gravelNoise.buffer = noiseBuf;
    gravelNoise.loop = true;
    const gravelFilter = ctx.createBiquadFilter();
    gravelFilter.type = "lowpass";
    gravelFilter.frequency.value = 580;
    const gravelGain = ctx.createGain();
    gravelGain.gain.value = 0;
    gravelNoise.connect(gravelFilter);
    gravelFilter.connect(gravelGain);
    gravelGain.connect(master);
    gravelNoise.start();
    this.gravelGain = gravelGain;

    // Dual-oscillator tactile kerb rumble strip (main knock + sub thump)
    const kerbGain = ctx.createGain();
    kerbGain.gain.value = 0;
    kerbGain.connect(master);
    this.kerbGain = kerbGain;

    const kerbOsc = ctx.createOscillator();
    kerbOsc.type = "triangle";
    kerbOsc.frequency.value = 48;
    kerbOsc.connect(kerbGain);
    kerbOsc.start();
    this.kerbOsc = kerbOsc;

    const kerbSubGain = ctx.createGain();
    kerbSubGain.gain.value = 0.65;
    kerbSubGain.connect(kerbGain);
    const kerbSubOsc = ctx.createOscillator();
    kerbSubOsc.type = "sine";
    kerbSubOsc.frequency.value = 24;
    kerbSubOsc.connect(kerbSubGain);
    kerbSubOsc.start();
    this.kerbSubOsc = kerbSubOsc;
  }

  private mountProfileLoops(profileId: string): void {
    if (!this.ctx || !this.onLoadGain || !this.offLoadGain || !this.chestShelf) return;
    this.stopEngineLoops();

    const spec = COMBUSTION_SPECS[profileId] ?? COMBUSTION_SPECS["openwheel-formula"]!;
    let pair = this.bufferCache.get(profileId);
    if (!pair) {
      pair = buildCombustionBuffers(this.ctx, spec);
      this.bufferCache.set(profileId, pair);
    }

    this.chestShelf.frequency.value = spec.chestHz;
    this.chestShelf.gain.value = spec.chestBoostDb;

    const onSrc = this.ctx.createBufferSource();
    onSrc.buffer = pair.onLoad;
    onSrc.loop = true;
    onSrc.connect(this.onLoadGain);
    onSrc.start();
    this.onLoadSrc = onSrc;

    const offSrc = this.ctx.createBufferSource();
    offSrc.buffer = pair.offLoad;
    offSrc.loop = true;
    offSrc.connect(this.offLoadGain);
    offSrc.start();
    this.offLoadSrc = offSrc;
  }

  private stopEngineLoops(): void {
    try { this.onLoadSrc?.stop(); } catch { /* already stopped */ }
    try { this.offLoadSrc?.stop(); } catch { /* already stopped */ }
    this.onLoadSrc?.disconnect();
    this.offLoadSrc?.disconnect();
    this.onLoadSrc = null;
    this.offLoadSrc = null;
  }

  /**
   * Fires a short low-mid exhaust pop / crackle transient on sequential upshifts & downshifts.
   */
  private triggerExhaustPop(when: number, level: number): void {
    if (!this.ctx || !this.noiseBuffer || !this.engineBus) return;
    const src = this.ctx.createBufferSource();
    src.buffer = this.noiseBuffer;

    const bp = this.ctx.createBiquadFilter();
    bp.type = "bandpass";
    bp.frequency.value = 220;
    bp.Q.value = 1.6;

    const env = this.ctx.createGain();
    env.gain.setValueAtTime(0.001, when);
    env.gain.exponentialRampToValueAtTime(level, when + 0.012);
    env.gain.exponentialRampToValueAtTime(0.001, when + 0.095);

    src.connect(bp);
    bp.connect(env);
    env.connect(this.engineBus);
    src.start(when, Math.random() * 1.2, 0.12);
  }
}
