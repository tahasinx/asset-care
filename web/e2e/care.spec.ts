import { expect, test, type Browser, type Page } from '@playwright/test';

const password = 'asset-care-demo';
async function enter(page: Page, email: string) {
  await page.goto('/login');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Password').fill(password);
  await page.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
  await page.waitForURL(/\/(overview|jobs|faults|platform)$/);
}
async function as(browser: Browser, email: string) {
  const page = await (await browser.newContext()).newPage();
  await enter(page, email);
  return page;
}
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64');

test.beforeEach(({ page }) => { page.on('pageerror', (e) => { throw e; }); });

test('from a scanned label to a repaired machine', async ({ page, browser }) => {
  await page.goto('/l/demo-chl-01');
  await expect(page.getByRole('heading', { name: 'Water chiller' })).toBeVisible();
  await page.getByLabel('What is wrong?').fill('Loud bang, then silence');
  await page.getByLabel('The machine stands still').check();
  await page.locator('input[type=file]').setInputFiles({ name: 'chiller.png', mimeType: 'image/png', buffer: png });
  await expect(page.getByAltText('Your photo')).toBeVisible();
  await page.getByLabel('Your name').fill('Rina');
  await page.getByRole('button', { name: 'Send report' }).click();
  await expect(page.getByText('Thank you, it has arrived')).toBeVisible();

  const manager = await as(browser, 'manager@rupsha.demo');
  await manager.goto('/faults');
  const report = manager.locator('.faults > li', { hasText: 'Loud bang' });
  await expect(report.getByRole('img')).toBeVisible();
  await report.getByRole('button', { name: 'Make it a job' }).click();
  await manager.getByLabel('Technician').selectOption({ label: 'Arif Mollah' });
  await manager.getByRole('dialog').getByRole('button', { name: 'Make it a job' }).click();
  await manager.waitForURL(/jobs\//);
  await expect(manager.locator('.job-asset .hang')).toHaveClass(/down/);

  const tech = await as(browser, 'technician@rupsha.demo');
  await tech.goto(manager.url());
  await tech.getByRole('button', { name: 'Start' }).click();
  await tech.getByRole('button', { name: 'Part', exact: true }).click();
  await tech.getByRole('dialog').getByLabel('Part', { exact: true }).selectOption({ label: 'GAS-134 Refrigerant R134a' });
  await tech.getByLabel('Quantity').fill('2.5');
  await tech.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await expect(tech.getByText('Took 2.5 × Refrigerant R134a')).toBeVisible();
  await tech.getByRole('button', { name: 'Time', exact: true }).click();
  await tech.getByRole('button', { name: '1 h', exact: true }).click();
  await tech.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await tech.getByRole('button', { name: 'Finish' }).click();
  await tech.getByLabel('What was done').fill('Found and closed the leak, refilled');
  await tech.getByLabel('Cause').fill('Wear');
  await tech.getByRole('dialog').getByRole('button', { name: 'Finish' }).click();
  await expect(tech.getByText('Found and closed the leak, refilled')).toBeVisible();
  await expect(tech.locator('.job-asset .hang')).toHaveClass(/running/);
  // Costs are for managers.
  await expect(tech.getByText('৳')).toHaveCount(0);
  await manager.reload();
  await expect(manager.locator('.card-top', { hasText: 'What happened' })).toContainText('৳4,345.00');
});

test('a technician works without a network, and the phone sends it later', async ({ page, context }) => {
  await enter(page, 'technician@rupsha.demo');
  await expect(page.getByText('Stored on this device at')).toBeVisible();
  // The service worker has to be in charge before the network goes away.
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.reload();
  const job = page.locator('.jobs li', { hasText: 'Generator test run' });
  await expect(job).toBeVisible();
  await context.setOffline(true);
  await page.goto('/jobs');
  await job.click();
  await expect(page.getByText('No network')).toBeVisible();
  await page.getByRole('button', { name: 'Start' }).click();
  await page.getByLabel('Run for 20 minutes under load').check();
  await page.getByLabel(/Battery voltage/).fill('22');
  await page.getByLabel(/Battery voltage/).press('Enter');
  await expect(page.getByText('Outside the limits')).toBeVisible();
  // The phone knows the rules too: a required line is still open.
  await page.getByRole('button', { name: 'Finish' }).click();
  await page.getByLabel('What was done').fill('Ran it, battery is weak');
  await page.getByRole('dialog').getByRole('button', { name: 'Finish' }).click();
  await expect(page.getByText('Required lines of the checklist still open: 1')).toBeVisible();
  await page.getByRole('button', { name: 'Cancel', exact: true }).click();
  await page.getByLabel(/Coolant temperature/).fill('81');
  await page.getByLabel(/Coolant temperature/).press('Enter');
  await page.getByRole('button', { name: 'Finish' }).click();
  await page.getByLabel('What was done').fill('Ran it, battery is weak');
  await page.getByRole('dialog').getByRole('button', { name: 'Finish' }).click();
  await expect(page.locator('.job-tags').getByText('Done')).toBeVisible();
  // It survives closing the app.
  await page.goto('/jobs');
  await expect(page.getByText('Not sent yet: 5')).toBeVisible();
  await expect(job).toHaveCount(0);
  await context.setOffline(false);
  await expect(page.getByText('Not sent yet')).toHaveCount(0, { timeout: 20_000 });
  await page.goto('/work');
  await page.getByRole('button', { name: 'Done' }).click();
  await page.getByRole('link', { name: 'Generator test run' }).first().click();
  await expect(page.getByText('Ran it, battery is weak')).toBeVisible();
  await expect(page.getByText('Outside the limits')).toBeVisible();
});

test('a new company signs up, adds a machine and invites a technician', async ({ page, browser }) => {
  await page.goto('/signup');
  await page.getByLabel('Company').fill('Tallinn Timber');
  await page.getByLabel('Currency').selectOption('EUR');
  await page.getByLabel('Your name').fill('Mari Tamm');
  await page.getByLabel('Email').fill('mari@timber.test');
  await page.getByLabel('Password').fill('sawdust and oak');
  await page.getByRole('main').getByRole('button', { name: 'Sign up' }).click();
  await expect(page.getByText('Start with your machines')).toBeVisible();
  await page.goto('/equipment');
  await page.getByRole('button', { name: 'Locations' }).click();
  await page.getByLabel('New location').fill('Saw hall');
  await page.getByRole('dialog').getByRole('button', { name: 'Add' }).click();
  await expect(page.getByRole('dialog').getByText('Machines: 0')).toBeVisible();
  await page.getByRole('button', { name: 'Close' }).click();
  await page.getByRole('button', { name: 'Add machine' }).click();
  await page.getByRole('textbox', { name: 'Code' }).fill('saw-1');
  await page.getByLabel('Name', { exact: true }).fill('Band saw');
  await page.getByLabel('Location').selectOption({ label: 'Saw hall' });
  await page.getByLabel('Purchase price').fill('12500.50');
  await page.getByLabel('Meter counts').fill('h');
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('heading', { name: 'Band saw' })).toBeVisible();
  await expect(page.getByText('€12,501').first()).toBeVisible();

  await page.getByRole('button', { name: 'Plan service' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('What has to be done?').fill('Change the blade');
  await dialog.getByLabel('Every', { exact: true }).fill('');
  await dialog.getByLabel('Or every so many h').fill('200');
  await dialog.getByRole('button', { name: 'Add a line' }).click();
  await dialog.getByLabel('What to check').fill('Blade tension');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('Every 200 h')).toBeVisible();

  await page.getByRole('button', { name: 'Label', exact: true }).click();
  await expect(page.getByAltText('QR code of SAW-1')).toBeVisible();
  await page.getByRole('button', { name: 'Close' }).click();

  await page.goto('/settings/people');
  await page.getByLabel('Email').fill('jaan@timber.test');
  await page.getByRole('button', { name: 'Make link' }).click();
  const link = await page.getByLabel('Invitation link').last().inputValue();
  const jaan = await (await browser.newContext()).newPage();
  await jaan.goto(link);
  await expect(jaan.getByRole('heading', { name: 'Join Tallinn Timber' })).toBeVisible();
  await jaan.getByLabel('Your name').fill('Jaan');
  await jaan.getByLabel('Password').fill('sawdust and pine');
  await jaan.getByRole('button', { name: 'Create account' }).click();
  await jaan.waitForURL(/\/jobs$/);
  await jaan.goto('/equipment');
  await expect(jaan.locator('.place li')).toHaveCount(1);
});

test('stock, plan and the service console', async ({ page, browser }) => {
  await enter(page, 'owner@fjell.demo');
  await page.goto('/parts');
  await page.getByRole('button', { name: 'Add part' }).click();
  await page.getByLabel('Code').fill('blt-1');
  await page.getByLabel('Name').fill('Mixer belt');
  await page.getByLabel('Minimum').fill('2');
  await page.getByRole('button', { name: 'Save' }).click();
  await page.getByRole('link', { name: 'Mixer belt' }).click();
  await expect(page.getByText('Order now')).toBeVisible();
  await page.getByRole('button', { name: 'Receive' }).click();
  await page.getByLabel(/How much arrived/).fill('4');
  await page.getByLabel(/Price per/).fill('129.90');
  await page.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByText('Order now')).toHaveCount(0);
  await expect(page.getByRole('cell', { name: '+4' })).toBeVisible();

  await page.goto('/settings/plan');
  await expect(page.getByText(/Trial: \d days left/)).toBeVisible();
  await page.locator('.plans .card', { hasText: 'Team' }).getByRole('button', { name: 'Ask for this plan' }).click();
  await expect(page.getByText('Asked for')).toBeVisible();

  const staff = await as(browser, 'service@assetcare.demo');
  const row = staff.getByRole('row', { name: /Fjell Bakery/ });
  await expect(row.getByText('Asks for Team')).toBeVisible();
  await row.getByRole('button', { name: 'Edit' }).click();
  await staff.getByLabel('Suspend').check();
  await staff.getByRole('button', { name: 'Save' }).click();
  await expect(row.getByText('Suspended')).toBeVisible();
  await page.goto('/overview');
  await expect(page).toHaveURL(/login/);
  await row.getByRole('button', { name: 'Edit' }).click();
  await staff.getByLabel('Suspend').uncheck();
  await staff.getByRole('button', { name: 'Save' }).click();
  await expect(row.getByText('Suspended')).toHaveCount(0);
});

test('every page opens in Bangla on a phone without overflowing', async ({ browser }) => {
  const context = await browser.newContext({ viewport: { width: 375, height: 760 }, locale: 'bn-BD' });
  const page = await context.newPage();
  const problems: string[] = [];
  page.on('console', (m) => { if (m.type() === 'error' && !m.location().url.includes('/shots/')) problems.push(m.text()); });
  page.on('pageerror', (e) => problems.push(e.message));
  await page.goto('/login');
  await page.getByRole('button', { name: 'মালিক' }).click();
  await page.waitForURL(/overview/);
  const asset = (await (await page.request.get('/api/assets')).json() as { id: string }[])[0]!.id;
  const part = (await (await page.request.get('/api/parts')).json() as { id: string }[])[0]!.id;
  for (const path of ['/', '/overview', '/jobs', '/faults', '/equipment', `/equipment/${asset}`, '/labels', '/work', '/schedules', '/parts', `/parts/${part}`, '/reports', '/activity', '/settings/people', '/settings/plan', '/settings/company', '/settings/keys', '/password']) {
    await page.goto(path);
    await expect(page.locator('main').first()).toContainText(/[\u0980-\u09ff]/);
    await page.waitForLoadState('networkidle');
    expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth), path).toBeLessThanOrEqual(0);
  }
  expect(problems).toEqual([]);
});

test('people only get the pages of their role', async ({ page }) => {
  await enter(page, 'reporter@rupsha.demo');
  for (const path of ['/work', '/reports', '/settings', '/platform', '/parts']) { await page.goto(path); await expect(page).toHaveURL(/faults/); }
  await page.getByRole('button', { name: 'Report fault' }).click();
  await page.getByLabel('Machine', { exact: true }).selectOption({ label: 'PMP-02 Dosing pump' });
  await page.getByLabel('What is wrong?').fill('Drips a little');
  await page.getByRole('button', { name: 'Send report' }).click();
  await expect(page.getByText('Drips a little')).toBeVisible();
});
