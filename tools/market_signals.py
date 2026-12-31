"""Derive bounded filter priorities, never item prices. Requires numpy.
Usage: python tools/market_signals.py [path/to/market.zip]
"""
from pathlib import Path
import gzip
import json
import sys
import zipfile
import numpy as np

data = Path(__file__).resolve().parents[1] / 'data'
out = {}
with zipfile.ZipFile(sys.argv[1] if len(sys.argv) > 1 else data / 'market.zip') as archive:
    for path in archive.namelist():
        if not path.endswith('/model.json'):
            continue
        model = json.loads(archive.read(path))['knn']
        segment = path.split('/')[-2]
        features = [f.replace('+#', '#') for f in model['features']]

        def floats(name):
            return np.frombuffer(archive.read(path.replace('model.json', name+'.f32')), np.float32)

        prices = floats('prices')
        values = np.round(floats('knn').reshape(len(prices), -1) / model['sqrt_weights'] * model['scale'] + model['mean'], 3)
        valid = np.isfinite(prices) & (prices > 0)
        # Compare upper rolls to the remaining rows of this equipment segment.
        # Stratify by damage (where present) and number of active properties.
        bands = np.minimum(3, np.count_nonzero(values > 0, axis=1) // 4)
        if 'dps_total' in features:
            bands += 4 * np.minimum(7, np.floor(values[:, features.index('dps_total')] / 75)).astype(int)
        strata = [valid & (bands == b) for b in np.unique(bands)]
        signals = {}
        for f, column in zip(features, values.T):
            positive = column[column > 0]
            if len(positive) < 60 or f.startswith('dps_'):
                continue
            cut = np.median(positive)
            high = column >= cut
            support, score = 0, 0
            for mask in strata:
                h, l = prices[mask & high], prices[mask & ~high]
                n = min(len(h), len(l))
                if n < 25:
                    continue
                support += n
                score += n * np.clip(np.log2(np.median(h) / np.median(l)), -3, 3)
            if support >= 60 and score / support >= .35:
                signals[f] = [float(cut), round(4 * score / support), int(support)]
        if signals:
            out[segment] = signals
raw = json.dumps(out, separators=(',', ':'), sort_keys=True).encode()
(data / 'signals.gz').write_bytes(gzip.compress(raw, mtime=0))
print(len(out), 'segments,', sum(map(len, out.values())), 'supported signals')
