describe('New server preferences', () => {
	it('saves the first stream preference and speed limit and restores both on reload', () => {
		cy.basePageSetup({
			seed: 194, plexServerCount: 2, plexMovieLibraryCount: 1, plexTvShowLibraryCount: 0,
			movieDownloadTask: 0, tvShowDownloadTask: 0,
			override: {
				settings: (settings) => {
					settings.serverSettings.data.shift();
					return settings;
				},
			},
		}).then(({ plexServers, settings }) => {
			const server = plexServers[0]!;
			const other = { ...settings.serverSettings.data[0]! };
			const saved = { machineIdentifier: server.machineIdentifier, plexServerName: '', downloadSpeedLimit: 0, allowStreamDownloader: true };
			const openConfig = () => {
				cy.getCy(`server-drawer-item-${server.id}`).filter(':visible').first().closest('.q-expansion-item').find('[data-cy^="server-dialog-"]').click();
				cy.getCy('server-dialog-tab-3').click();
			};

			cy.visitEmptyPage();
			openConfig();
			cy.getCy('download-speed-limit-input').find('input').should('have.value', '0 kB/s');
			cy.getCy('server-stream-downloader-toggle').should('have.attr', 'aria-checked', 'false').click();
			cy.wait('@settingsUpdate').its('request.body.serverSettings.data').should('deep.equal', [other, saved]);
			cy.getCy('download-speed-limit-input').find('input').type('{selectall}{backspace}768').blur();
			cy.wait('@settingsUpdate').its('request.body.serverSettings.data').should('deep.equal', [other, { ...saved, downloadSpeedLimit: 768 }]);

			cy.reload();
			openConfig();
			cy.getCy('server-stream-downloader-toggle').should('have.attr', 'aria-checked', 'true');
			cy.getCy('download-speed-limit-input').find('input').should('have.value', '768 kB/s');
		});
	});
});
