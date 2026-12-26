/** Feeds (docs/workspaces.md, "Feeds"). Names are as the API gave them. */

/** What a feed lists: the person's New, one saved view, or (for a calendar app) when what they follow is due. */
export type AlertFeedKind = 'new' | 'view' | 'calendar';

/**
 * One of the caller's feeds in the workspace. `name` is "New", "Calendar" or the saved view's name; `prefix` is the start of its
 * secret, to tell feeds apart. The address itself is shown once, when the feed is made.
 */
export interface AlertFeed {
  id: string;
  kind: AlertFeedKind;
  viewId: string | null;
  name: string;
  prefix: string;
  createdAt: string;
  lastReadAt: string | null;
}

/** A new feed: its secret and the path to read it at (under the app's origin), shown this once. */
export interface CreatedAlertFeed {
  secret: string;
  path: string;
  feed: AlertFeed;
}
