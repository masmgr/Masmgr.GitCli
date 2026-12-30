import { execFileSync } from 'node:child_process';
import { appendFileSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const states = ['Killed', 'Survived', 'NoCoverage', 'Timeout', 'CompileError', 'Ignored'];
const empty = () => Object.fromEntries(states.map(key => [key, 0]));
const missed = counts => counts.Survived + counts.NoCoverage;
const metricsFile = 'mutation-metrics.json';

function score(counts) {
    const detected = counts.Killed + counts.Timeout;
    const total = detected + missed(counts);
    return total ? Math.round(10000 * detected / total) / 100 : null;
}

export function summarize(report) {
    const counts = empty();
    const files = [];
    // Stryker includes excluded files, even when only Parsers/**/*.cs was selected.
    for (const [path, file] of Object.entries(report.files)) {
        const match = path.replaceAll('\\', '/').match(/(?:^|\/)Parsers\/(.+\.cs)$/);
        if (!match) continue;
        const local = empty();
        for (const { status } of file.mutants) {
            if (!states.includes(status)) throw new Error(`Unknown Stryker status ${status}`);
            local[status]++;
            counts[status]++;
        }
        files.push({ name: match[1], counts: local });
    }
    if (!files.length) throw new Error('No parser files found in the mutation report.');
    files.sort((a, b) => missed(b.counts) - missed(a.counts) || a.name.localeCompare(b.name));
    return { counts, files };
}

function gh(...args) {
    return execFileSync('gh', ['run', ...args, '--repo', process.env.GITHUB_REPOSITORY],
        { encoding: 'utf8', timeout: 15000, stdio: ['ignore', 'pipe', 'pipe'] });
}

export function loadHistory(current, ref, run = gh) {
    const history = [];
    const dir = mkdtempSync(join(tmpdir(), 'mutation-history-'));
    try {
        const runs = JSON.parse(run('list', '--workflow', 'mutation.yml', '--status', 'success',
            `--branch=${ref}`, '--limit', '8', '--json', 'number,databaseId,createdAt'));
        for (const item of runs.sort((a, b) => b.number - a.number)) {
            if (item.number >= current || history.length === 7) continue;
            try {
                const target = join(dir, String(item.databaseId));
                run('download', String(item.databaseId), '--name', 'parser-mutation-metrics', '--dir', target);
                const counts = JSON.parse(readFileSync(join(target, metricsFile), 'utf8'));
                if (!states.every(key => Number.isSafeInteger(counts[key]) && counts[key] >= 0)) {
                    throw new Error('Invalid counts');
                }
                history.push({ ...item, counts });
            } catch {
                console.warn(`Skipping unavailable metrics for run #${item.number}.`);
            }
        }
    } catch {
        console.warn('Could not list prior mutation runs. Showing current results only.');
    } finally {
        rmSync(dir, { recursive: true, force: true });
    }
    return history.reverse();
}

const percent = value => value === null ? 'N/A' : `${value.toFixed(2)}%`;
const signed = value => `${value > 0 ? '+' : ''}${value}`;

function bar(value) {
    if (value === null) return '—';
    const units = Math.round(value * 2);
    const blocks = '█'.repeat(Math.floor(units / 8)) + ' ▏▎▍▌▋▊▉'[units % 8].trim();
    return '`' + blocks.padEnd(25, '░') + '`';
}

export function markdown({ counts, files }, history, current, repoUrl) {
    const previous = history.at(-1)?.counts;
    const value = score(counts);
    const change = previous && value !== null && score(previous) !== null
        ? ` (${signed((value - score(previous)).toFixed(2))} pp vs #${history.at(-1).number})` : '';
    const lines = [
        `## Parser mutation score · ${percent(value)}${change}`,
        '',
        '| Outcome | Current | Previous | Change |',
        '|---|---:|---:|---:|',
        ...states.map(key => `| ${key} | ${counts[key]} | ${previous?.[key] ?? '—'} | ${previous ? signed(counts[key] - previous[key]) : '—'} |`),
        '',
        'The score counts killed and timed-out mutations as detected. It excludes compile errors and ignored mutations.',
        '',
        '### Score trend',
        '',
        '| Run | Date (UTC) | Score | 0–100% | Survived | Uncovered |',
        '|---:|---|---:|---|---:|---:|',
    ];
    for (const item of [...history, { ...current, counts }]) {
        const result = score(item.counts);
        const link = `[#${item.number}](${repoUrl}/actions/runs/${item.databaseId})`;
        lines.push(`| ${link} | ${item.createdAt.slice(0, 10)} | ${percent(result)} | ${bar(result)} | ${item.counts.Survived} | ${item.counts.NoCoverage} |`);
    }
    if (!previous) lines.push('', 'No earlier successful run with available metrics on this ref.');
    lines.push('', '### Parser files with the most surviving or uncovered mutations', '',
        '| File | Score | Survived | Uncovered | Total missed |',
        '|---|---:|---:|---:|---:|');
    for (const file of files.filter(file => missed(file.counts)).slice(0, 5)) {
        const name = file.name.replace(/[^a-zA-Z0-9_./-]/g, '_');
        const c = file.counts;
        lines.push(`| ${name} | ${percent(score(c))} | ${c.Survived} | ${c.NoCoverage} | ${missed(c)} |`);
    }
    lines.push('', 'Download `parser-mutation-reports` from this run for the full HTML and JSON reports.', '');
    return lines.join('\n');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    if (process.argv.length !== 3) throw new Error('Expected exactly one mutation report.');
    const result = summarize(JSON.parse(readFileSync(process.argv[2], 'utf8')));
    const env = process.env;
    const current = { number: Number(env.GITHUB_RUN_NUMBER), databaseId: env.GITHUB_RUN_ID,
        createdAt: new Date().toISOString() };
    const history = loadHistory(current.number, env.GITHUB_REF_NAME);
    writeFileSync(metricsFile, JSON.stringify(result.counts) + '\n');
    appendFileSync(env.GITHUB_STEP_SUMMARY, markdown(result, history, current,
        `${env.GITHUB_SERVER_URL}/${env.GITHUB_REPOSITORY}`));
}
