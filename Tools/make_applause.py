"""Edit the CC0 stereo recording 'Applause 2.WAV' by Sandermotions for the game and offline audition.

Source and license: https://freesound.org/people/Sandermotions/sounds/277021/
Original file: https://commons.wikimedia.org/wiki/File:277021_sandermotions_applause-2.wav
"""
import wave
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "Tools/AudioSources/277021_sandermotions_applause-2.wav"
OUT = ROOT / "Documents/Audio/Table/Applause.wav"
GAME_OUT = ROOT / "Assets/Holdem/Resources/Audio/Table/Applause.wav"
RATE = 44100
LENGTH = 2.88


def applause():
    with wave.open(str(SOURCE), "rb") as wav:
        rate = wav.getframerate()
        if wav.getnchannels() != 2 or wav.getsampwidth() != 2:
            raise ValueError("Expected a stereo 16-bit PCM recording")
        data = np.frombuffer(wav.readframes(wav.getnframes()), "<i2").reshape(-1, 2) / 32768.0

    # Match the natural rise to a quieter passage, skipping the long sustained
    # ovation and the voices at the end. Both segments run at their original speed.
    t = np.arange(round(LENGTH * rate)) / rate
    first, last = round(.39 * rate), round(2.40 * rate)
    blend = np.clip((t - 1.33) / .40, 0, 1)[:, None] * np.pi / 2
    mix = data[first:first + len(t)] * np.cos(blend) + data[last:last + len(t)] * np.sin(blend)
    mix *= np.minimum(t / .037, 1)[:, None]
    mix *= np.sin(np.clip((LENGTH - t) / 1.05, 0, 1) * np.pi / 2)[:, None] ** 2

    # Keep the original stereo image, rolling off stage rumble and sharp slaps.
    # The tapered ends let us resample to the same rate as the other table sounds.
    spectrum = np.fft.rfft(mix, axis=0)
    hz = np.fft.rfftfreq(len(mix), 1 / rate)
    gain = np.interp(hz, [0, 80, 210, 1000, 2500, 5500, 15000, 20000],
                        [0, .1, 1, 1, .90, .79, .65, 0])
    frames = round(LENGTH * RATE)
    signal = np.fft.irfft(spectrum * gain[:, None], n=frames, axis=0) * frames / len(t)
    # Round off the nearest hand claps without flattening the room ambience.
    signal[[0, -1]] = 0
    return .68 * np.tanh(signal * 2.39)


if __name__ == "__main__":
    samples = applause()
    OUT.parent.mkdir(parents=True, exist_ok=True)
    with wave.open(str(OUT), "wb") as wav:
        wav.setparams((2, 2, RATE, 0, "NONE", "uncompressed"))
        wav.writeframes(np.rint(samples * 32767).astype("<i2").tobytes())
    GAME_OUT.parent.mkdir(parents=True, exist_ok=True)
    GAME_OUT.write_bytes(OUT.read_bytes())
