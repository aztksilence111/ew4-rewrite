"""Aggregate sampled call stacks inside actual game action requests; not wall-clock timing."""
import argparse
import collections
import json
from pathlib import Path


def summarize(path):
    data = json.loads(path.read_text(encoding='utf-8-sig'))
    names = [f['name'] for f in data['shared']['frames']]
    inclusive, exclusive = collections.Counter(), collections.Counter()
    total = 0
    for profile in data['profiles']:
        stack = []
        last = profile['startValue']
        for event in profile['events']:
            elapsed = event['at'] - last
            if elapsed > 0 and any('Ew4.Client.ClientGame.Action(' in names[f] for f in stack) \
                    and any('g__Advance|' in names[f] for f in stack):
                total += elapsed
                for frame in set(stack):
                    inclusive[names[frame]] += elapsed
                methods = [names[f] for f in stack if names[f] not in ('CPU_TIME', 'UNMANAGED_CODE_TIME')]
                if methods:
                    exclusive[methods[-1]] += elapsed
            if event['type'] == 'O':
                stack.append(event['frame'])
            else:
                assert stack.pop() == event['frame']
            last = event['at']
    return dict(sampledActionTime=total, unit=data['profiles'][0]['unit'], diagnosticOnly=True,
                includesGcAndUnmanagedWaits=True, excludesInitialStorySetup=True, notExactCpuPercent=True,
                inclusive=[dict(method=k, weight=v, percent=100*v/total) for k, v in inclusive.most_common(70)
                           if not k.startswith(('Process64 ', 'NavigationRegression!')) and k not in ('Threads', '(Non-Activities)')],
                exclusive=[dict(method=k, weight=v, percent=100*v/total) for k, v in exclusive.most_common(25)])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument('trace', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    result = summarize(args.trace)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(result))
