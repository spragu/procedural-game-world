import { mkdir } from 'node:fs/promises';
import { dirname } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { chromium } from 'playwright';

const [atlasUrl, archivePath] = process.argv.slice(2);
if (!atlasUrl || !archivePath) throw new Error('Supply the atlas URL and the output archive path.');

const deadline = Date.now() + 30_000;
while (true) {
    try {
        if ((await fetch(atlasUrl, { signal: AbortSignal.timeout(1_000) })).ok) break;
    } catch (error) {
        if (Date.now() >= deadline) throw new Error(`Atlas host did not start at ${atlasUrl}.`, { cause: error });
    }
    if (Date.now() >= deadline) throw new Error(`Atlas host did not start at ${atlasUrl}.`);
    await delay(250);
}

const browser = await chromium.launch({ channel: process.env.WORLD_ATLAS_BROWSER_CHANNEL || undefined });
try {
    const page = await browser.newPage();
    await page.goto(atlasUrl);
    await page.locator('canvas[data-frame-id][data-generating="false"]').waitFor({ timeout: 90_000 });
    const [download] = await Promise.all([
        page.waitForEvent('download', { timeout: 60_000 }),
        page.getByRole('button', { name: 'Export .pworld', exact: true }).click(),
    ]);
    await mkdir(dirname(archivePath), { recursive: true });
    await download.saveAs(archivePath);
    console.log(`Exported the browser golden world to ${archivePath}.`);
} finally {
    await browser.close();
}
