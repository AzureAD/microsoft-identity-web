// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.
'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');

async function main() {
    const root = path.resolve(__dirname, '../..');
    const action = path.resolve(process.argv[2] || '');
    const pin = 'cc9ac13ce81036c9b67fcfe2cb95ca366684b9ea';
    const git = (...args) => execFileSync('git', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
    assert.equal(git('-C', action, 'rev-parse', 'HEAD'), pin, 'Test must use the exact pinned action');
    const directory = path.join(root, 'artifacts', 'benchmark-action-integration');
    fs.rmSync(directory, { recursive: true, force: true });
    fs.mkdirSync(directory, { recursive: true });
    process.chdir(directory);
    git('init', '-q', '-b', 'master');
    git('config', 'user.name', 'Local benchmark test');
    git('config', 'user.email', 'benchmark-test@example.com');
    fs.writeFileSync('source.txt', 'first source');
    git('add', 'source.txt');
    git('commit', '-qm', 'First test source');
    const first = git('rev-parse', 'HEAD');
    fs.writeFileSync('source.txt', 'second source');
    git('commit', '-qam', 'Second test source');
    const second = git('rev-parse', 'HEAD');
    git('checkout', '--orphan', 'gh-pages');
    git('rm', '-rf', '.');
    fs.writeFileSync('.nojekyll', '');
    git('add', '.nojekyll');
    git('commit', '-qm', 'Initial local Pages');
    git('checkout', 'master');

    fs.mkdirSync('reports/nested', { recursive: true });
    const fixture = JSON.parse(fs.readFileSync(path.join(__dirname, 'Fixtures', 'token-acquisition.bdn.json'), 'utf8'));
    fs.writeFileSync('reports/first-report-full-compressed.json', JSON.stringify(fixture));
    fs.writeFileSync('reports/nested/extra-report-full-compressed.json', JSON.stringify({
        Benchmarks: [1, 20].map(size => ({
            FullName: `NewClass.Method(Size: ${size})`,
            Statistics: { Mean: size * 100, StandardDeviation: size, N: 2 }
        }))
    }));
    execFileSync('pwsh', ['-NoProfile', '-File', path.join(__dirname, 'Merge-BenchmarkReports.ps1'),
        '-ReportsDirectory', path.join(directory, 'reports'), '-OutputPath', path.join(directory, 'aggregate.json')],
    { stdio: 'inherit' });
    process.env.GITHUB_REPOSITORY = 'AzureAD/microsoft-identity-web';
    process.env.GITHUB_WORKFLOW = 'Local pinned action integration';
    const github = require(path.join(action, 'node_modules', '@actions', 'github'));
    const { extractResult } = require(path.join(action, 'dist', 'src', 'extract.js'));
    const writerPath = path.join(action, 'dist', 'src', 'write.js');
    const writeBenchmark = (...args) => {
        // Each workflow action invocation starts a fresh process/module state.
        delete require.cache[require.resolve(writerPath)];
        return require(writerPath).writeBenchmark(...args);
    };
    const config = {
        name: 'Offline-windows2022-net8', tool: 'benchmarkdotnet',
        outputFilePath: path.join(directory, 'aggregate.json'),
        ghPagesBranch: 'gh-pages', benchmarkDataDirPath: path.join(directory, 'benchmarks/master/offline'),
        skipFetchGhPages: true, autoPush: false, maxItemsInChart: null,
        commentOnAlert: false, commentAlways: false, summaryAlways: false,
        alertThreshold: 1.3, failThreshold: 1.3, failOnAlert: true, alertCommentCcUsers: []
    };
    const commit = id => ({ id, message: 'Local test commit', timestamp: new Date().toISOString(),
        url: `https://github.com/AzureAD/microsoft-identity-web/commit/${id}`,
        author: { name: 'Test' }, committer: { name: 'Test' } });
    github.context.payload = { head_commit: commit(first) };
    const baseline = await extractResult(config);
    assert.equal(baseline.benches.length, 4);
    assert.equal(baseline.benches.filter(b => b.name.startsWith('NewClass.')).length, 2);
    assert(baseline.benches.every(b => b.unit === 'ns' && !('Memory' in b)));
    await writeBenchmark(baseline, config);
    console.log('PASS actual pinned parser, local Git storage, first-run baseline and dashboard');

    github.context.payload = { head_commit: commit(second) };
    const regression = await extractResult(config);
    regression.benches = regression.benches.map(b => ({ ...b, value: b.value * 1.31 }));
    await assert.rejects(() => writeBenchmark(regression, config), /performance regression/i);
    const data = JSON.parse(git('show', 'gh-pages:benchmarks/master/offline/data.js').slice('window.BENCHMARK_DATA = '.length));
    assert.equal(data.entries[config.name].length, 2, 'Regression must be stored before failure');
    assert.equal(data.entries[config.name][1].commit.id, second);
    assert(git('show', 'gh-pages:benchmarks/master/offline/index.html').includes('Benchmark'));
    console.log('PASS actual 130% gate retains regression in Git before failing');

    await writeBenchmark(regression, { ...config, name: 'RequiresLab-windows2022-net8',
        benchmarkDataDirPath: path.join(directory, `benchmarks/lab/${second}/requireslab`) });
    const masterAfter = JSON.parse(git('show', 'gh-pages:benchmarks/master/offline/data.js').slice('window.BENCHMARK_DATA = '.length));
    assert.equal(masterAfter.entries[config.name].length, 2);
    console.log('PASS separate RequiresLab/lab dashboard does not modify Offline/master history');

    // Exercise the real consumer against a local bare remote, not a mocked Git API.
    const remote = path.join(directory, 'remote.git');
    git('init', '--bare', '-q', remote);
    git('remote', 'add', 'origin', remote);
    git('push', '-u', 'origin', 'master', 'gh-pages');
    const envelope = {
        SchemaVersion: 1, Repository: 'AzureAD/microsoft-identity-web', DefinitionId: 3100,
        RunId: '123-1', Category: 'Offline', Profile: 'windows2022-net8', SourceSha: second,
        SourceBranch: 'refs/heads/master', Reason: 'Manual', CollectedUtc: new Date().toISOString(),
        Report: JSON.parse(fs.readFileSync('aggregate.json', 'utf8'))
    };
    git('checkout', 'gh-pages');
    fs.mkdirSync('benchmarks/inbox/Offline', { recursive: true });
    fs.writeFileSync('benchmarks/inbox/Offline/123-1.json', JSON.stringify(envelope));
    git('add', 'benchmarks/inbox/Offline');
    git('commit', '-qm', 'Queue local test inbox');
    git('push', 'origin', 'gh-pages');
    git('checkout', 'master');
    const pages = path.join(directory, 'pages');
    git('clone', '-q', '-b', 'gh-pages', remote, pages);
    const output = path.join(directory, 'publication');
    const receive = (command, publisherRef = 'refs/heads/master', category = 'Offline') => execFileSync('pwsh', ['-NoProfile', '-File',
        path.join(__dirname, 'Receive-BenchmarkInbox.ps1'), '-Command', command,
        '-Category', category, '-PagesDirectory', pages, '-OutputDirectory', output,
        '-PublisherRef', publisherRef], { stdio: 'inherit' });
    receive('Prepare', 'refs/heads/another-branch');
    assert(!fs.existsSync(path.join(output, 'publication.json')), 'Branch dispatch must not consume another branch');
    receive('Prepare');
    const state = JSON.parse(fs.readFileSync(path.join(output, 'publication.json'), 'utf8'));
    assert.equal(state.SourceSha, second);
    assert.equal(state.DataPath, `benchmarks/lab/${second}/offline`, 'Manual master runs must remain isolated');
    const inboxConfig = { ...config, name: state.Suite, outputFilePath: path.join(output, 'aggregate.json'),
        benchmarkDataDirPath: path.join(directory, state.DataPath) };
    const inboxBench = await extractResult(inboxConfig);
    await writeBenchmark(inboxBench, inboxConfig);
    git('push', 'origin', 'gh-pages');
    receive('Complete');
    git('fetch', 'origin', 'gh-pages');
    assert(git('show', 'FETCH_HEAD:benchmarks/published/Offline/123-1.json').includes(second));
    assert.throws(() => git('show', 'FETCH_HEAD:benchmarks/inbox/Offline/123-1.json'));
    console.log('PASS actual inbox consumer, manual-master isolation, source SHA, data verification and acknowledgement');

    fs.mkdirSync(path.join(pages, 'benchmarks/inbox/Offline'), { recursive: true });
    fs.writeFileSync(path.join(pages, 'benchmarks/inbox/Offline/124-1.json'),
        JSON.stringify({ ...envelope, RunId: '124-1', DefinitionId: 999 }));
    assert.throws(() => receive('Prepare'));
    console.log('PASS untrusted pipeline provenance rejected');
    fs.writeFileSync(path.join(pages, 'benchmarks/inbox/Offline/124-1.json'),
        JSON.stringify({ ...envelope, RunId: '124-1', SourceBranch: 'refs/heads/test-branch' }));
    receive('Prepare', 'refs/heads/test-branch');
    const branchState = JSON.parse(fs.readFileSync(path.join(output, 'publication.json'), 'utf8'));
    assert.equal(branchState.DataPath, `benchmarks/lab/${second}/offline`);
    console.log('PASS manual branch dispatch can consume its own lab inbox only');

    git('-C', pages, 'reset', '--hard', 'origin/gh-pages');
    fs.mkdirSync(path.join(pages, 'benchmarks/inbox/RequiresLab'), { recursive: true });
    fs.writeFileSync(path.join(pages, 'benchmarks/inbox/RequiresLab/125-1.json'),
        JSON.stringify({ ...envelope, RunId: '125-1', Category: 'RequiresLab' }));
    git('-C', pages, 'add', 'benchmarks/inbox/RequiresLab');
    git('-C', pages, '-c', 'user.name=Local benchmark test', '-c', 'user.email=benchmark-test@example.com',
        'commit', '-qm', 'Queue local RequiresLab inbox');
    git('-C', pages, 'push', 'origin', 'gh-pages');
    receive('Prepare', 'refs/heads/master', 'RequiresLab');
    const labState = JSON.parse(fs.readFileSync(path.join(output, 'publication.json'), 'utf8'));
    assert.equal(labState.Suite, 'RequiresLab-windows2022-net8');
    assert.equal(labState.DataPath, `benchmarks/lab/${second}/requireslab`);
    git('fetch', 'origin', 'gh-pages');
    git('branch', '-f', 'gh-pages', 'FETCH_HEAD');
    const labConfig = { ...config, name: labState.Suite, outputFilePath: path.join(output, 'aggregate.json'),
        benchmarkDataDirPath: path.join(directory, labState.DataPath) };
    await writeBenchmark(await extractResult(labConfig), labConfig);
    git('push', 'origin', 'gh-pages');
    receive('Complete', 'refs/heads/master', 'RequiresLab');
    git('fetch', 'origin', 'gh-pages');
    assert(git('show', 'FETCH_HEAD:benchmarks/published/RequiresLab/125-1.json').includes(second));
    console.log('PASS RequiresLab inbox, suite, dashboard path and acknowledgement');
}
main().catch(error => { console.error(error); process.exitCode = 1; });
