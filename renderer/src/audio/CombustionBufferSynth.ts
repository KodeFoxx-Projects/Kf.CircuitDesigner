export type CombustionSpec = {
  id: string;
  baseRpm: number;
  idleRpm: number;
  redlineRpm: number;
  /** Firing angles in degrees over a 720-degree 4-stroke cycle (or 2 revolutions for 2-stroke) */
  firingAnglesDeg: number[];
  /** Per-firing amplitude weights (uneven cross-plane V8 rumble vs even F1/I4) */
  firingWeights: number[];
  /** Number of 720-degree cycles baked into the seamless loop for natural non-robotic variation */
  loopCycles: number;
  /** Pressure pulse decay time in ms */
  pulseMs: number;
  /** Cylinder / header ring frequency Hz */
  ringHz: number;
  /** Primary & secondary exhaust pipe comb reflection delays in ms */
  pipeDelay1Ms: number;
  pipeDelay2Ms: number;
  pipeFeedback1: number;
  pipeFeedback2: number;
  /** Combustion gas turbulence noise mixed into each firing pulse */
  gasNoiseMix: number;
  /** Warm asymmetric exhaust saturation */
  drive: number;
  /** Tone lowpass range (idle -> full load) */
  toneIdleHz: number;
  toneLoadHz: number;
  /** Low-shelf chest resonance Hz & dB */
  chestHz: number;
  chestBoostDb: number;
};

export const COMBUSTION_SPECS: Record<string, CombustionSpec> = {
  // Apex Formula: tight, aggressive F1 V8/V6-turbo racing exhaust bark — throaty chest + metallic collector, zero mosquito whine
  "openwheel-formula": {
    id: "openwheel-formula",
    baseRpm: 7200,
    idleRpm: 4200,
    redlineRpm: 13500,
    firingAnglesDeg: [0, 90, 180, 270, 360, 450, 540, 630],
    firingWeights: [1.0, 0.94, 1.03, 0.95, 0.99, 1.04, 0.93, 1.01],
    loopCycles: 18,
    pulseMs: 1.55,
    ringHz: 460,
    pipeDelay1Ms: 2.3,
    pipeDelay2Ms: 4.9,
    pipeFeedback1: 0.44,
    pipeFeedback2: 0.24,
    gasNoiseMix: 0.36,
    drive: 3.1,
    toneIdleHz: 380,
    toneLoadHz: 1550,
    chestHz: 175,
    chestBoostDb: 6.5
  },

  // Valkyrie GT3: deep, muscular cross-plane V8 endurance roar with authentic uneven bank lope & chest bass
  "gt3-endurance": {
    id: "gt3-endurance",
    baseRpm: 4400,
    idleRpm: 1200,
    redlineRpm: 8400,
    firingAnglesDeg: [0, 82, 184, 266, 360, 462, 538, 634],
    firingWeights: [1.14, 0.76, 1.08, 0.82, 0.95, 1.18, 0.74, 0.98],
    loopCycles: 14,
    pulseMs: 2.85,
    ringHz: 245,
    pipeDelay1Ms: 4.1,
    pipeDelay2Ms: 8.6,
    pipeFeedback1: 0.50,
    pipeFeedback2: 0.30,
    gasNoiseMix: 0.42,
    drive: 3.8,
    toneIdleHz: 240,
    toneLoadHz: 940,
    chestHz: 125,
    chestBoostDb: 9.0
  },

  // Corsa TCR: punchy 2.0L turbo inline-4 touring car with gritty 4-into-1 exhaust bark
  "touring-tcr": {
    id: "touring-tcr",
    baseRpm: 3800,
    idleRpm: 1000,
    redlineRpm: 7200,
    firingAnglesDeg: [0, 178, 362, 540],
    firingWeights: [1.06, 0.92, 1.04, 0.95],
    loopCycles: 14,
    pulseMs: 3.1,
    ringHz: 310,
    pipeDelay1Ms: 3.5,
    pipeDelay2Ms: 7.4,
    pipeFeedback1: 0.46,
    pipeFeedback2: 0.25,
    gasNoiseMix: 0.38,
    drive: 3.3,
    toneIdleHz: 270,
    toneLoadHz: 1080,
    chestHz: 145,
    chestBoostDb: 7.5
  },

  // KZ2 Shifter: snappy 125cc 2-stroke single with tuned expansion-chamber braap
  "kart-kz2": {
    id: "kart-kz2",
    baseRpm: 7600,
    idleRpm: 3500,
    redlineRpm: 14500,
    firingAnglesDeg: [0, 360],
    firingWeights: [1.04, 0.96],
    loopCycles: 20,
    pulseMs: 1.9,
    ringHz: 540,
    pipeDelay1Ms: 2.05,
    pipeDelay2Ms: 4.3,
    pipeFeedback1: 0.56,
    pipeFeedback2: 0.32,
    gasNoiseMix: 0.44,
    drive: 4.2,
    toneIdleHz: 360,
    toneLoadHz: 1620,
    chestHz: 190,
    chestBoostDb: 5.5
  }
};

export type EngineBufferPair = {
  onLoad: AudioBuffer;
  offLoad: AudioBuffer;
};

/**
 * Generates seamless periodic multi-cycle internal-combustion AudioBuffers (On-Load + Off-Throttle Overrun)
 * from cylinder firing angles, asymmetric pressure pulses, per-cycle variance, combustion gas turbulence,
 * and circular exhaust-pipe comb resonance — sounding organically mechanical rather than synth-like.
 */
export function buildCombustionBuffers(ctx: AudioContext, spec: CombustionSpec): EngineBufferPair {
  const sr = ctx.sampleRate;
  // Exact integer sample length for spec.loopCycles of 720-degree cycles at baseRpm => 100% click-free wrap!
  const cycleSeconds = 120.0 / spec.baseRpm;
  const totalSamples = Math.max(4096, Math.round(spec.loopCycles * cycleSeconds * sr));

  const onLoad = synthesizePass(ctx, spec, totalSamples, sr, true);
  const offLoad = synthesizePass(ctx, spec, totalSamples, sr, false);
  return { onLoad, offLoad };
}

function synthesizePass(
  ctx: AudioContext,
  spec: CombustionSpec,
  totalSamples: number,
  sr: number,
  isOnLoad: boolean
): AudioBuffer {
  const raw = new Float32Array(totalSamples);
  const samplesPerCycle = totalSamples / spec.loopCycles;
  const tauSamples = (spec.pulseMs * (isOnLoad ? 1.0 : 0.72) * 0.001) * sr;
  const pulseLen = Math.min(totalSamples, Math.ceil(tauSamples * 8.5));
  const ringOmega = (2 * Math.PI * spec.ringHz * (isOnLoad ? 1.0 : 0.86)) / sr;

  // Deterministic LCG PRNG so audio texture is consistent & reproducible
  let seed = hashString(spec.id) ^ (isOnLoad ? 0x51a7 : 0x9b23);
  const rand = (): number => {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
    return (seed / 0xffffffff) * 2 - 1;
  };

  // 1. Stamp discrete asymmetric combustion pressure pulses at every firing event across all cycles
  for (let cyc = 0; cyc < spec.loopCycles; cyc++) {
    for (let f = 0; f < spec.firingAnglesDeg.length; f++) {
      const angle = spec.firingAnglesDeg[f] ?? 0;
      const baseW = spec.firingWeights[f] ?? 1.0;

      // Subtle cycle-to-cycle combustion jitter (+/- 1.2 deg, +/- 9% pressure) kills robotic synth feel!
      const jitterDeg = rand() * 1.25;
      const ampVar = baseW * (1.0 + rand() * 0.09) * (isOnLoad ? 1.0 : 0.52);
      const startPos = Math.floor(((cyc + (angle + jitterDeg) / 720.0) * samplesPerCycle) % totalSamples);

      // Occasional exhaust overrun pop during off-throttle decel!
      const isOverrunPop = !isOnLoad && rand() > 0.84;
      const popGain = isOverrunPop ? 1.65 : 1.0;

      let lpNoise = 0;
      for (let k = 0; k < pulseLen; k++) {
        const u = k / tauSamples;
        // Asymmetric pressure front (fast sharp rise, rounded tail) + scavenging dip + header ring
        const env = u * Math.exp(1.0 - u);
        const scavenge = -0.34 * Math.exp(-u * 0.55) * Math.sin(k * ringOmega);
        const subThump = isOnLoad ? 0.55 * Math.sin(Math.min(Math.PI, u * 1.15)) * Math.exp(-u * 0.45) : 0.28 * Math.exp(-u * 0.7);

        // Warm low-passed exhaust gas burst riding the combustion pressure envelope
        lpNoise = lpNoise * 0.72 + rand() * 0.28;
        const gas = lpNoise * env * spec.gasNoiseMix * (isOverrunPop ? 2.1 : 1.0);

        const sample = (env + scavenge + subThump + gas) * ampVar * popGain;
        const idx = (startPos + k) % totalSamples;
        raw[idx] = (raw[idx] ?? 0) + sample;
      }
    }
  }

  // 2. Circular exhaust-pipe standing-wave comb resonator (2 passes for seamless wrap-around resonance!)
  const d1 = Math.max(4, Math.round(spec.pipeDelay1Ms * 0.001 * sr));
  const d2 = Math.max(8, Math.round(spec.pipeDelay2Ms * 0.001 * sr));
  const fb1 = spec.pipeFeedback1 * (isOnLoad ? 1.0 : 0.75);
  const fb2 = spec.pipeFeedback2 * (isOnLoad ? 1.0 : 0.65);

  const pipe = new Float32Array(totalSamples);
  for (let pass = 0; pass < 2; pass++) {
    for (let i = 0; i < totalSamples; i++) {
      const i1 = (i - d1 + totalSamples) % totalSamples;
      const i2 = (i - d2 + totalSamples) % totalSamples;
      const prev1 = pass === 0 && i < d1 ? (raw[i1] ?? 0) : (pipe[i1] ?? 0);
      const prev2 = pass === 0 && i < d2 ? (raw[i2] ?? 0) : (pipe[i2] ?? 0);
      pipe[i] = (raw[i] ?? 0) + fb1 * prev1 - fb2 * prev2;
    }
  }

  // 3. Asymmetric warm exhaust saturation + DC removal + gentle smoothing + normalization
  const drive = spec.drive * (isOnLoad ? 1.0 : 0.68);
  let mean = 0;
  for (let i = 0; i < totalSamples; i++) {
    const x = (pipe[i] ?? 0) * 0.36;
    const sat = Math.tanh((x + 0.16 * x * x) * drive);
    pipe[i] = sat;
    mean += sat;
  }
  mean /= totalSamples;

  let peak = 1e-4;
  for (let i = 0; i < totalSamples; i++) {
    const v = (pipe[i] ?? 0) - mean;
    pipe[i] = v;
    const av = Math.abs(v);
    if (av > peak) peak = av;
  }

  const outBuf = ctx.createBuffer(1, totalSamples, sr);
  const ch = outBuf.getChannelData(0);
  const norm = 0.88 / peak;
  for (let i = 0; i < totalSamples; i++) {
    ch[i] = (pipe[i] ?? 0) * norm;
  }
  return outBuf;
}

function hashString(s: string): number {
  let h = 2166136261;
  for (let i = 0; i < s.length; i++) {
    h ^= s.charCodeAt(i);
    h = Math.imul(h, 16777619);
  }
  return h >>> 0;
}
