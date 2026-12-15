<template>
	<q-btn
		icon="mdi-account"
		:aria-label="$t('components.account-selector.label')"
		flat
		rounded
		data-cy="account-selector-btn"
		style="padding: 0.5rem">
		<q-menu>
			<q-list class="account-selector-list">
				<template v-if="accountsDisplay.length > 0">
					<!--  Title  -->
					<q-item-label header>
						{{ $t('components.account-selector.title') }}
					</q-item-label>

					<!--  Account Row  -->
					<q-item
						v-for="(account, index) in accountsDisplay"
						:key="index"
						v-close-popup
						clickable
						tabindex="0"
						@click="updateActiveAccountId(account.id)">
						<q-item-section class="account-selector-details">
							<q-item-label>{{ account.displayName }}</q-item-label>
							<q-item-label
								v-if="account.username"
								caption>
								{{ account.username }}
							</q-item-label>
						</q-item-section>
						<q-item-section side>
							<q-btn
								flat
								icon="mdi-refresh"
								class="account-selector-refresh"
								:loading="account.loading"
								:disable="!!accountStore.pendingAccessRefresh"
								:data-cy="`refresh-account-${account.id}-btn`"
								:aria-label="`${t('components.account-selector.title')}: ${account.displayName}`"
								@click.stop="dialogStore.openRefreshPlexAccountAccessDialog({ scope: 'account', id: account.id })" />
						</q-item-section>
					</q-item>
				</template>
				<!--	No account found -->
				<q-item-label v-else>
					{{ t('components.app-bar.no-accounts') }}
				</q-item-label>
				<q-separator />
				<!-- Log out Button -->
				<q-item
					clickable
					@click="onLogOut">
					<q-item-section>
						<q-item-label>{{ $t('components.account-selector.log-out-button') }}</q-item-label>
					</q-item-section>
					<q-item-section side>
						<q-icon name="mdi-logout" />
					</q-item-section>
				</q-item>
			</q-list>
		</q-menu>
	</q-btn>
</template>

<script setup lang="ts">
import { useSettingsStore, useAccountStore, useAuthenticationStore, useDialogStore } from '@store';
import { useI18n } from 'vue-i18n';
import { useSubscription } from '@vueuse/rxjs';

const { t } = useI18n();
const settingsStore = useSettingsStore();
const accountStore = useAccountStore();
const authStore = useAuthenticationStore();
const dialogStore = useDialogStore();

const accountsDisplay = computed(() => {
	const pending = accountStore.pendingAccessRefresh;
	const loadingAccountId = pending?.scope === 'account' ? pending.id : null;
	return [
		{
			id: 0,
			displayName: t('components.account-selector.all-accounts'),
			loading: loadingAccountId === 0,
			username: '',
		},
		...accountStore.accounts
			.filter((x) => x.isEnabled)
			.map((x) => {
				return {
					id: x.id,
					displayName: accountStore.getAccountDisplayName(x.id),
					loading: loadingAccountId === x.id,
					username: accountStore.getAccountUserName(x.id),
				};
			}),
	];
});

function updateActiveAccountId(accountId: number): void {
	settingsStore.generalSettings.activeAccountId = accountId;
}
function onLogOut(): void {
	useSubscription(authStore.logout().subscribe());
}
</script>

<style lang="scss">
.account-selector-list {
  max-width: min(100vw, 28rem);

  .account-selector-details {
    min-width: 0;

    .q-item__label {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
  }

  .account-selector-refresh {
    min-width: 44px;
    min-height: 44px;
  }
}
</style>
