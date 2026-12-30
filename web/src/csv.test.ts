import { expect, test } from 'vitest';
import { csv } from './pages/Reports';

test('a downloaded table cannot run anything in a spreadsheet', () => {
  expect(csv([['Code', 'He said "no"'], ['=HYPERLINK("x")', 1.5]])).toBe('\ufeff"Code","He said ""no"""\r\n"\'=HYPERLINK(""x"")",1.5\r\n');
});
