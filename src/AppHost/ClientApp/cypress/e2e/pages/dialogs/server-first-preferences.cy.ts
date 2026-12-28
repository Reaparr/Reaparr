describe('New server preferences', () => {
	it('saves the first stream preference and custom week and restores both on reload', () => {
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
			const saved = { machineIdentifier: server.machineIdentifier, plexServerName: '', allowStreamDownloader: true };
			const openConfig = () => {
				cy.getCy(`server-drawer-item-${server.id}`).filter(':visible').first().closest('.q-expansion-item').find('[data-cy^="server-dialog-"]').click();
				cy.getCy('server-dialog-tab-3').click();
			};

			cy.visitEmptyPage();
			openConfig();
			cy.getCy('server-download-schedule-enabled').should('have.attr', 'aria-checked', 'false');
			cy.getCy('server-stream-downloader-toggle').should('have.attr', 'aria-checked', 'false').click();
			cy.wait('@settingsUpdate').its('request.body.serverSettings.data').should('deep.equal', [other, saved]);
			cy.getCy('server-download-schedule-edit').click();
			cy.getCy('schedule-pause-mode').should('have.attr', 'aria-checked', 'true');
			cy.getCy('schedule-limit-mode').click();
			cy.getCy('schedule-limit-input').find('input').type('0');
			cy.getCy('schedule-cell-0-18').click();
			cy.getCy('schedule-limit-input').should('have.class', 'highlight-border-box-active');
			cy.contains('[role="alert"]', 'Enter a speed limit first.').should('be.visible').and(($alert) => {
				const toast = $alert[0]!;
				const { left, top, width, height } = toast.getBoundingClientRect();
				expect(toast.contains(toast.ownerDocument.elementFromPoint(left + width / 2, top + height / 2))).to.equal(true);
			}).find('.q-notification__actions button').click();
			cy.contains('[role="alert"]', 'Enter a speed limit first.').should('not.exist');
			cy.get('.q-dialog').should('have.length', 2);
			cy.getCy('schedule-limit-input').find('input').clear().type('768').blur();
			cy.getCy('schedule-cell-0-18').click();
			const downloadSchedule = { enabled: false, useReaparrTime: false, days: { Monday: { '09:00': 768, '09:30': null } } };
			cy.wait('@settingsUpdate').its('request.body.serverSettings.data').should('deep.equal', [other, { ...saved, downloadSchedule }]);

			cy.reload();
			openConfig();
			cy.getCy('server-stream-downloader-toggle').should('have.attr', 'aria-checked', 'true');
			cy.getCy('server-download-schedule-enabled').should('have.attr', 'aria-checked', 'false');
			cy.getCy('server-download-schedule-edit').click();
			cy.getCy('schedule-cell-0-18').should('have.attr', 'aria-label').and('include', '768 kB/s');
		});
	});
});
