import { resolve } from 'path';
import { fileURLToPath } from 'url';
import { defineConfig } from 'cypress';
import cypressSplit from 'cypress-split';
import vitePreprocessor from 'cypress-vite';

const __dirname = fileURLToPath(new URL('.', import.meta.url));

export default defineConfig({
	projectId: '7arca4',
	env: {
		BASE_URL: 'http://localhost:3030',
	},
	video: false,
	screenshotOnRunFailure: false,
	e2e: {
		viewportHeight: 1080,
		viewportWidth: 1920,
		setupNodeEvents(on, config) {
			on(
				'file:preprocessor',
				vitePreprocessor({
					configFile: resolve(__dirname, './cypress/vite.config.ts'),
					mode: 'development',
				}),
			);
			// Leave local runs (including explicit --spec selections) untouched.
			if (process.env.SPLIT) {
				cypressSplit(on, config);
			}
			return config;
		},
	},
});
