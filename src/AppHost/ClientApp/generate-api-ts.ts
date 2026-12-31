import { execFileSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { mkdir, mkdtempDisposable, rename } from 'node:fs/promises';
import { resolve } from 'node:path';
import { generateApi } from 'swagger-typescript-api';

const output = './src/types/api/generated';
await mkdir('../obj', { recursive: true });
await using stage = await mkdtempDisposable(resolve('../obj/openapi-'));
const schema = resolve(stage.path, 'internal.json');
const generated = resolve(stage.path, 'generated');
const previous = resolve(stage.path, 'previous');

execFileSync('dotnet', [
	'run', '--project', '../AppHost.csproj', '--no-launch-profile', '--disable-build-servers', '-p:CSharpier_Bypass=true',
	'--', '--export-internal-openapi', schema,
], { stdio: 'inherit' });

await generateApi({
	input: schema,
	output: generated,
	templates: './src/types/api/templates/modular',
	httpClientType: 'axios',
	apiClassName: 'GeneratedApiClient',
	modular: true,
	moduleNameIndex: 1,
	sortTypes: true,
});

// Move the complete directory so removed API modules disappear only after generation succeeds.
const hadOutput = existsSync(output);
if (hadOutput) await rename(output, previous);
try {
	await rename(generated, output);
} catch (error) {
	if (hadOutput) await rename(previous, output);
	throw error;
}
