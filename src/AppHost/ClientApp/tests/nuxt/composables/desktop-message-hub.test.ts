import { afterEach, describe, expect, test, vi } from 'vitest';
import { canSendDesktopMessage, sendDesktopMessage } from '@composables/desktop-message-hub';
import { DesktopMessageType } from '@dto';
import type { DesktopMessageDTO } from '@dto';

afterEach(() => {
	vi.unstubAllGlobals();
});

describe('sendDesktopMessage()', () => {
	test('Should serialize the message as JSON and hand it to the Photino bridge when it is callable', () => {
		// Arrange
		const sendMessage = vi.fn();
		vi.stubGlobal('external', { sendMessage });
		const message: DesktopMessageDTO = {
			type: DesktopMessageType.ExternalLink,
			value: 'https://reaparr.xiomax.nl/downloads',
		};

		// Act
		sendDesktopMessage(message);

		// Assert
		expect(sendMessage).toHaveBeenCalledTimes(1);
		expect(sendMessage.mock.contexts[0]).toBe(window.external);
		expect(sendMessage).toHaveBeenCalledWith('{"type":"ExternalLink","value":"https://reaparr.xiomax.nl/downloads"}');
	});

	test('Should JSON-escape embedded quotes and backslashes so the bridge receives valid JSON', () => {
		// Arrange
		const sendMessage = vi.fn();
		vi.stubGlobal('external', { sendMessage });
		const message: DesktopMessageDTO = {
			type: DesktopMessageType.DesktopReady,
			value: 'a "quoted" \\value\\',
		};

		// Act
		sendDesktopMessage(message);

		// Assert
		expect(sendMessage).toHaveBeenCalledWith('{"type":"DesktopReady","value":"a \\"quoted\\" \\\\value\\\\"}');
	});

	test.each([undefined, {}, { sendMessage: 'not-a-function' }])('Should skip serialization when the bridge is unavailable: %j', (bridge) => {
		// Arrange
		vi.stubGlobal('external', bridge);
		const toJSON = vi.fn();
		const message = { type: DesktopMessageType.ExternalLink, value: 'https://example.com', toJSON };

		// Act
		sendDesktopMessage(message);

		// Assert
		expect(canSendDesktopMessage()).toBe(false);
		expect(toJSON).not.toHaveBeenCalled();
	});
});
