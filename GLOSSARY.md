# Reaparr

Reaparr downloads media from Plex and can notify external services about selected changes.

## Language

### External notifications

**Notification Event**:
A named occurrence in Reaparr that a **Notification Integration** can subscribe to.
_Avoid_: Log entry, delivery attempt

**Notification Integration**:
A named connection to a webhook destination or Apprise service that receives notifications for its selected **Notification Events**.
_Avoid_: Subscription (for the whole integration)

**Event Category**:
A group of related **Notification Event** types, such as Downloads or Library Sync.

### Plex

**Plex Access**:
A Plex account's permission to use a particular Plex server or library, independent of whether the server can currently be reached.
_Avoid_: Online status, connectivity

**Plex Reachability**:
Whether Reaparr can reach a Plex server without relying on a Plex account's credentials.
_Avoid_: Plex Access

### Storage

**Folder Storage Observation**:
What Reaparr found during one check of a configured folder: whether the directory existed and, when available, its free space and total capacity. Unknown capacity does not mean the directory was missing or had no free space.
