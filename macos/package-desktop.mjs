// Preserve the existing npm entry point for local release tooling.
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

const args = process.argv.slice(2);
if (args.length > 1 || (args.length && !['universal', '--app-only'].includes(args[0]))) {
  throw new Error('Use npm --prefix macos run package for the universal DMG.');
}
const build = fileURLToPath(new URL('./build.sh',import.meta.url));
execFileSync('bash',[build,...args.filter(value=>value === '--app-only')],{stdio:'inherit'});
