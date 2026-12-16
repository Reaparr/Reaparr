import type { NamedColor } from 'quasar';
import { PlexSubscriptionStatus } from '@dto';

export interface IPlexSubscriptionDisplayInput {
	subscriptionStatus: PlexSubscriptionStatus;
	hasPlexPass: boolean;
	hasRemoteWatchPass: boolean;
	subscriptionDescription?: string | null;
	subscriptionPlan?: string | null;
	subscribedAt?: string | null;
}

export interface IPlexSubscriptionChip {
	value: string;
	color: NamedColor;
	cy: string;
	tooltip?: string;
}

export function usePlexSubscriptionDisplay() {
	const { t } = useI18n();

	function getSubscriptionPassChip(subscription: IPlexSubscriptionDisplayInput): IPlexSubscriptionChip {
		if (subscription.subscriptionStatus === PlexSubscriptionStatus.Unknown) {
			return { value: t('components.account-subscription.pass.unknown'), color: 'grey', cy: 'unknown' };
		}
		if (subscription.subscriptionStatus === PlexSubscriptionStatus.Inactive) {
			return { value: t('components.account-subscription.pass.none'), color: 'grey', cy: 'none' };
		}
		if (subscription.hasPlexPass) {
			return {
				value: t('components.account-subscription.pass.plex-pass'),
				color: 'amber',
				cy: 'plex-pass',
				tooltip: formatPlanValue(subscription.subscriptionPlan?.trim() || ''),
			};
		}
		if (subscription.hasRemoteWatchPass) {
			return {
				value: t('components.account-subscription.pass.remote-watch-pass'),
				color: 'info',
				cy: 'remote-watch-pass',
			};
		}
		return {
			value: subscription.subscriptionDescription || subscription.subscriptionPlan || t('components.account-subscription.status.active'),
			color: 'positive',
			cy: 'other',
		};
	}

	function getSubscriptionStatusText(status: PlexSubscriptionStatus): string {
		switch (status) {
			case PlexSubscriptionStatus.Active:
				return t('components.account-subscription.status.active');
			case PlexSubscriptionStatus.Inactive:
				return t('components.account-subscription.status.inactive');
			default:
				return t('components.account-subscription.status.unknown');
		}
	}

	function formatPlanValue(plan: string): string {
		const normalized = plan.trim().toLowerCase();
		if (normalized === 'monthly') return t('components.account-subscription.plan.monthly');
		if (normalized === 'yearly' || normalized === 'annual') return t('components.account-subscription.plan.yearly');
		if (normalized === 'lifetime') return t('components.account-subscription.plan.lifetime');
		return plan.trim();
	}

	function getSubscriptionPlanText(subscription: IPlexSubscriptionDisplayInput): string {
		const description = subscription.subscriptionDescription?.trim() || '';
		const plan = subscription.subscriptionPlan?.trim() ? formatPlanValue(subscription.subscriptionPlan) : '';

		if (description && plan) {
			if (description.toLowerCase() === plan.toLowerCase()) {
				return description;
			}
			return `${description} (${plan})`;
		}

		return description || plan;
	}

	return {
		getSubscriptionPassChip,
		getSubscriptionStatusText,
		getSubscriptionPlanText,
	};
}
