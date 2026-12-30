import assert from 'node:assert/strict';
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import test from 'node:test';
import { loadHistory, markdown, summarize } from './mutation-summary.mjs';

const file = (...statuses) => ({ mutants: statuses.map(status => ({ status })) });
const sample = summarize({ files: {
    'C:\\src\\Parsers\\A.cs': file('Killed', 'Timeout', 'Ignored', 'CompileError'),
    '/src/Parsers/B.cs': file('Survived', 'NoCoverage'),
    'Operations/C.cs': file('Killed', 'CompileError', 'Ignored'),
} });
const current = { number: 10, databaseId: 110, createdAt: '2026-05-01T12:30:00Z' };
const url = 'https://github.com/example/repo';

test('counts only parser mutations and ranks files by missed mutations', () => {
    assert.deepEqual(sample.counts, {
        Killed: 1, Timeout: 1, Survived: 1, NoCoverage: 1, CompileError: 1, Ignored: 1,
    });
    const summary = markdown(sample, [], current, url);
    assert.match(summary, /score · 50\.00%/);
    assert.match(summary, /No earlier successful run/);
    assert.ok(summary.includes('| B.cs | 0.00% | 1 | 1 | 2 |'));
    assert.ok(!summary.includes('A.cs'));
    assert.ok(summary.includes('[#10](https://github.com/example/repo/actions/runs/110)'));
});

test('does not silently score invalid reports or divide by zero', () => {
    assert.throws(() => summarize({ files: {} }), /No parser files/);
    assert.throws(() => summarize({ files: { 'Parsers/A.cs': file('Unknown') } }), /Unknown/);
    const result = summarize({ files: { 'Parsers/A.cs': file('Ignored') } });
    assert.match(markdown(result, [], current, url), /score · N\/A/);
});

test('compares with the latest available earlier run and skips missing or malformed metrics', () => {
    const run = (command, ...args) => {
        if (command === 'list') {
            assert.ok(args.includes('--branch=feature/one'));
            return JSON.stringify([7, 8, 11, 6, 10, 9].map(number =>
                ({ ...current, number, databaseId: number + 100 })));
        }
        if (args[0] === '109') throw new Error('Expired');
        const dir = args[args.indexOf('--dir') + 1];
        mkdirSync(dir);
        const counts = args[0] === '108' ? {} : { ...sample.counts, Survived: 0 };
        writeFileSync(join(dir, 'mutation-metrics.json'), JSON.stringify(counts));
    };
    const history = loadHistory(current.number, 'feature/one', run);
    assert.deepEqual(history.map(item => item.number), [6, 7]);
    const summary = markdown(sample, history, current, url);
    assert.ok(summary.includes('50.00% (-16.67 pp vs #7)'));
    assert.ok(summary.includes('| Survived | 1 | 0 | +1 |'));
    assert.ok(summary.indexOf('[#6]') < summary.indexOf('[#7]'));
});

test('an unavailable Actions API leaves the current summary usable', () => {
    assert.deepEqual(loadHistory(10, 'main', () => { throw new Error('Offline'); }), []);
});

test('shows at most seven earlier scores and expresses improvement in percentage points', () => {
    const run = (command, ...args) => {
        if (command === 'list') {
            return JSON.stringify(Array.from({ length: 8 }, (_, index) =>
                ({ ...current, number: index + 1, databaseId: index + 101 })));
        }
        const dir = args[args.indexOf('--dir') + 1];
        mkdirSync(dir);
        writeFileSync(join(dir, 'mutation-metrics.json'), JSON.stringify({ ...sample.counts, Survived: 2 }));
    };
    const history = loadHistory(10, 'main', run);
    assert.deepEqual(history.map(item => item.number), [2, 3, 4, 5, 6, 7, 8]);
    const summary = markdown(sample, history, current, url);
    assert.ok(summary.includes('50.00% (+10.00 pp vs #8)'));
    assert.equal(summary.match(/█+/g).length, 8);
});
