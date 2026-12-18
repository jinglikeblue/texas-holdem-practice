"""Render short original poker-table sounds into the project using Python + numpy."""
import wave
from pathlib import Path

import numpy as np

OUT = Path(__file__).resolve().parents[1] / "Assets/Holdem/Resources/Audio/Table"
OUT.mkdir(parents=True, exist_ok=True)
RATE = 44100


def clock(seconds):
    return np.arange(round(seconds * RATE)) / RATE


def write(name, samples, level=1):
    # Keep the transients. The in-game mixer sets the level relative to speech.
    samples -= samples.mean()
    samples /= max(1e-6, np.abs(samples).max())
    samples[-230:] *= np.linspace(1, 0, 230)
    samples[:25] *= np.linspace(0, 1, 25)
    with wave.open(str(OUT / (name + ".wav")), "wb") as clip:
        clip.setparams((1, 2, RATE, 0, "NONE", "uncompressed"))
        clip.writeframes(np.rint(samples * 29000 * level).astype("<i2").tobytes())


def put(track, at, clip, gain):
    start = round(at * RATE)
    size = min(len(clip), len(track) - start)
    if size > 0:
        track[start:start + size] += clip[:size] * gain


# Each impact combines a short broadband crack, the two disks vibrating and a
# softer sound conducted through the felt. Frequencies are in Hz, times in ms.
def texture(random, t, shape):
    # A different noise realization per contact avoids a repeated sample sound.
    f = np.fft.rfftfreq(len(t), 1 / RATE)
    noise = np.fft.rfft(random.standard_normal(len(t)))
    bands, gains = zip(*shape)
    y = np.fft.irfft(noise * np.interp(f, bands, gains), n=len(t))
    return y / y.std()


def clack(random, edge):
    """Edge impacts are brighter and ring longer than flat, hand-damped hits."""
    t = clock(.039) * 1000
    pitch = random.uniform(.855, 1.01)
    noise = texture(random, t, [(0, 0), (550, .06), (1700, .39), (3200, .50),
                                (5300, 1), (8200, .78), (11200, .33), (15500, 0)])
    y = noise * (.55 * np.exp(-t / .48) + .09 * np.exp(-t / 2.6))
    for freq, decay, level in [(1530, 1.7, .24), (2550, 2.5, .28), (3710, 3.1, .24),
                               (5210, 5.3, .34), (6850, 3.9, .30), (8470, 2.4, .21)]:
        f = freq * pitch * random.uniform(.91, 1.09)
        power = level * random.uniform(.45, 1.4)
        # Two slightly detuned modes beat against one another as the chips part.
        for ratio in [1, random.uniform(1.02, 1.085)]:
            phase = 2 * np.pi * f * ratio * t / 1000 + random.uniform(0, 2 * np.pi)
            y += power * np.sin(phase) * np.exp(-t / (decay * (.64 + .77 * edge)))
    body = texture(random, t, [(0, 0), (280, .12), (950, 1), (1500, .62), (2800, .23), (4400, 0)])
    y += (.48 - .32 * edge) * body * np.exp(-t / 2.45)
    return y * (1 - np.exp(-t / .056))


def glide(random, duration):
    # Grains catching on the cloth modulate a quieter, continuous scrape.
    t = clock(duration / 1000)
    fabric = texture(random, t, [(0, 0), (190, .04), (570, .86), (1100, 1), (2900, .5),
                                 (6300, .26), (9000, .13), (13000, 0)])
    points = np.arange(int(duration * .175) + 2)
    grains = np.interp(t * 175, points, random.uniform(.4, 1.5, len(points)))
    return fabric * grains * np.sin(np.pi * t * 1000 / duration) ** 1.4


def reflections():
    # Short, diffuse room response. Keep the initial hit dry and localizable.
    random = np.random.default_rng(731)
    t = clock(.105)
    air = texture(random, t, [(0, 0), (240, .35), (1200, 1), (6400, .36), (12500, 0)])
    tail = air * np.exp(-t / .038)
    tail[:100] = 0
    tail *= .40 / np.linalg.norm(tail)
    tail[[0, 136, 211, 347, 506, 705]] = [1, .25, -.17, .13, -.09, .082]
    return tail


room = reflections()


def chips(name, seed, length, hits, scatters=(), rubs=(), edge=.7, level=1):
    """Time accents by hand; let small secondary collisions fall between them."""
    random = np.random.default_rng(seed)
    y = np.zeros(round(length * RATE / 1000))
    for start, duration, gain in rubs:
        put(y, start / 1000, glide(random, duration), gain)
    contacts = list(hits)
    for start, end, count, gain in scatters:
        for _ in range(count):
            u = random.random()
            at = start + u * (end - start)
            contacts.append((at, gain * random.uniform(.22, .97) * (1 - .48 * u)))
    for at, gain in contacts:
        hardness = np.clip(edge + random.uniform(-.32, .32), 0, 1)
        put(y, at / 1000, clack(random, hardness), gain)
        if gain > .4:
            # A chip tips back onto its other edge after the initial strike.
            put(y, (at + random.uniform(2, 9)) / 1000, clack(random, .43), gain * .31)
    y = np.convolve(y, room)[:len(y)]
    write(name, np.tanh(y * .90), level)


# Primary contacts (time, strength), cascades (start, end, count, strength),
# and fabric strokes (start, duration, strength) all use the animation clock.
chips("Blinds", 18, 333, [(7, .87), (45, .51), (151, .86), (164, .57), (196, .54), (214, .26)],
      [(144, 201, 7, .41)], [(64, 75, .032)])
chips("Slide", 67, 148, [(12, .22), (37, .117), (77, .08)],
      [(19, 70, 7, .059)], [(1, 133, .052), (10, 80, .04)], edge=.34, level=.80)
chips("Small", 73, 243, [(6, .86), (19, .38), (66, .68), (116, .25), (142, .15)], edge=.57)
chips("Stack", 90, 346, [(8, .85), (41, .68), (118, 1), (142, .48), (190, .39), (226, .26)],
      [(6, 82, 11, .36), (89, 169, 10, .45)], [(20, 135, .026)], edge=.50)
chips("Push", 12, 504, [(11, .82), (42, .55), (105, 1), (128, .46), (182, .75),
                       (236, .52), (278, .68), (337, .42), (397, .22)],
      [(7, 144, 26, .47), (103, 306, 38, .41), (261, 360, 12, .32)],
      [(0, 264, .034), (54, 160, .025)], edge=.46, level=.94)
chips("Gather", 53, 366, [(29, .2), (89, .35), (141, .51), (195, .83), (221, .65), (275, .36)],
      [(50, 190, 17, .29), (155, 236, 22, .45)], [(0, 237, .058), (102, 135, .038)], edge=.43, level=.93)
chips("Sweep", 44, 380, [(6, 1), (17, .43), (68, .67), (106, .8), (148, .42),
                         (169, .54), (210, .34), (271, .26)],
      [(4, 147, 24, .51), (127, 256, 16, .39)], [(2, 164, .034)], edge=.80, level=.87)
chips("Return", 78, 283, [(9, .18), (93, .75), (123, .65), (178, .29)],
      [(77, 104, 3, .31)], [(0, 109, .064)], edge=.73, level=.95)
# Retain the retired refill sound for offline audition only.
chips("Refill", 81, 497, [(8, .77), (34, .36), (150, .86), (191, .53), (292, 1), (338, .57), (376, .29)],
      [(3, 57, 8, .35), (136, 189, 10, .39), (286, 347, 14, .45)], edge=.63)

# Preserve the card and knuckle recordings bit for bit. Their original stream
# started after the legacy chip renderer had consumed 548868 PCG64 draws.
rng = np.random.Generator(np.random.PCG64(34057))
rng.bit_generator.advance(548868)


def brush(duration, grain):
    # Band-limited friction with a smooth start and an irregular tail.
    t = clock(duration)
    n = rng.standard_normal(len(t))
    y = np.convolve(n, np.ones(grain) / grain, mode="same")
    y -= np.convolve(n, np.ones(60) / 60, mode="same")
    return y * np.sin(np.pi * t / duration) ** 1.6 * (.78 + .22 * np.cos(2 * np.pi * t * 42))


def felt_tap():
    """Damped thud used by the knuckle taps and cards meeting the felt."""
    t = clock(.102)
    ratio = rng.uniform(.86, 1.15)
    modes = [(195, .023, .8), (353, .012, .66), (749, .009, .43), (1240, .004, .18)]
    y = np.zeros_like(t)
    for freq, decay, power in modes:
        f = freq * ratio * rng.uniform(.935, 1.065)
        y += power * np.sin(2 * np.pi * f * t + rng.uniform(-.9, .9)) * np.exp(-t / decay)
    y += rng.standard_normal(len(t)) * np.exp(-t / .002) * .16
    return y * (1 - np.exp(-t / .00013))


y = np.zeros_like(clock(.265))
put(y, .004, felt_tap(), 1)
put(y, .121, felt_tap(), .78)
write("Check", y)


# Two edges flex in quick succession. A filtered, falling resonance gives the
# paper some body on phone speakers without making it sound like another chip.
def flex(length, pitch, falling):
    t = clock(length)
    phase = pitch * t - .5 * falling * t * t
    body = np.sin(2 * np.pi * phase) + .32 * np.sin(2 * np.pi * 2.27 * phase)
    noise = rng.standard_normal(len(t))
    dry = np.convolve(noise, np.hanning(15) / 7, mode="same")
    return (.38 * body + .82 * dry) * (1 - np.exp(-t / .001)) * np.exp(-t / .010)


def paper(name, length, strokes):
    y = np.zeros_like(clock(length))
    for at, sweep, weight, pitch, grain in strokes:
        put(y, at, brush(sweep, grain), weight)
        put(y, at + sweep * .46, brush(sweep * .58, grain + 5), weight * .62)
        put(y, at + sweep * .68, flex(.058, pitch, pitch * 6), weight * .61)
        put(y, at + sweep * .79, felt_tap(), weight * .21)
    # Avoid brittle noise at the leading edge, including at accelerated speeds.
    kernel = np.hanning(12)
    write(name, np.convolve(y, kernel / kernel.sum(), mode="same"))


# Alternate short pitches, then flip the packet, then fan it out. All timings
# inside one cue are in seconds. The game starts each cue at its own visual beat.
paper("PitchA", .094, [(.001, .058, .76, 568, 9)])
paper("PitchB", .089, [(.001, .051, .72, 466, 8)])
paper("Flip", .205, [(.0, .095, .98, 785, 8), (.067, .112, .93, 387, 13)])
paper("Deal", .270, [(.001, .097, .62, 507, 9), (.065, .106, .80, 462, 11),
                     (.123, .121, .88, 356, 13)])
paper("Fold", .221, [(.001, .138, .74, 387, 13), (.051, .122, .45, 326, 18)])
paper("Clear", .268, [(.001, .109, .57, 444, 12), (.049, .175, .94, 333, 16),
                      (.094, .120, .41, 317, 13)])

# A felted wooden tap cues the player's turn. The higher modes fade before the
# body. Filter the impact noise so it adds texture without a bright click.
t = clock(.165)
phase = t + .0015 * (1 - np.exp(-t / .015))
y = np.zeros_like(t)
for hz, decay, strength in [(265, .038, 1), (413, .023, .44), (633, .013, .21)]:
    y += strength * np.sin(2 * np.pi * hz * phase) * np.exp(-t / decay)
kernel = np.hanning(130)
noise = np.random.default_rng(24011).standard_normal(len(t))
y += 1.8 * np.convolve(noise, kernel / kernel.sum(), mode="same") * np.exp(-t / .013)
y *= 1 - np.exp(-(t / .005) ** 2)
tail = round(.04 * RATE)
y[-tail:] *= np.linspace(1, 0, tail) ** 2
write("Turn", y)

# Two warm notes only on a net gain, below the landing of the chips in the mix.
notes = [330, 495]
y = np.zeros_like(clock(.205 + .078 * len(notes)))
t = clock(.25)
for i, hz in enumerate(notes):
    note = np.sin(t * hz * 2 * np.pi) + .135 * np.sin(t * hz * 4.03 * np.pi)
    put(y, i * .078, note * np.exp(-t / .063) * (1 - np.exp(-t / .004)), .95)
write("Win", y)
