import SwiftUI
import VitalStreamKit

/// The server's notices, read only: what happened, when, and what it concerns. There are no health values in them.
/// Marking a notice read happens on the server's web page.
struct NoticesView: View {
    let center: NoticeCenter

    var body: some View {
        List {
            if center.failed || center.cancelFailed {
                Section {
                    Label(center.cancelFailed ? "The request could not be cancelled. Try again."
                          : "The notices could not be refreshed." + (center.feed == nil ? "" : " The list below is older."),
                          systemImage: "wifi.exclamationmark")
                        .foregroundStyle(.red)
                }
            }
            if let feed = center.feed {
                if let date = feed.resetDueAt {
                    PendingRequestSection(
                        title: "A reset of the account is due", cancelTitle: "Cancel the reset", date: date,
                        pending: .reset, center: center)
                }
                if let date = feed.deletionDueAt {
                    PendingRequestSection(
                        title: "Deleting the account is due", cancelTitle: "Cancel the deletion", date: date,
                        pending: .deletion, center: center)
                }
                if let date = feed.phoneUnpairDueAt {
                    PendingRequestSection(
                        title: "Unpairing this iPhone was asked on the web. It holds your keys and is unpaired",
                        cancelTitle: "Keep this iPhone paired", date: date, pending: .phoneUnpair, center: center,
                        message: "This iPhone stays paired and keeps your keys. If you did not ask for the unpairing, "
                            + "someone has your passkey: remove the passkeys you do not know on the web page.",
                        ownerReason: "Keep this iPhone paired")
                }
                Section {
                    if feed.notices.isEmpty {
                        Label("No notices.", systemImage: "checkmark.circle").foregroundStyle(.secondary)
                    }
                    ForEach(feed.notices) { notice in
                        NoticeRow(notice: notice, isUnread: center.isUnread(notice))
                    }
                } footer: {
                    Text("Read only. Mark notices as read on your server's web page.")
                }
            } else if !center.failed {
                ProgressView().frame(maxWidth: .infinity).accessibilityLabel("Loading")
            }
        }
        .privacyCover()
        .navigationTitle("Notices")
        .task { await center.load() }
        .refreshable { await center.load() }
        .onDisappear { center.markShownAsSeen() }
    }
}

private struct NoticeRow: View {
    let notice: NoticeItem
    let isUnread: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack {
                if isUnread {
                    StatusChip(text: "New", symbol: "circle.fill", tint: .blue)
                }
                Text(notice.createdAt, style: .relative).font(.footnote).foregroundStyle(.secondary)
            }
            Text(notice.text)
        }
        .accessibilityElement(children: .combine)
    }
}

/// The row that opens the notices, with the number not seen yet.
struct NoticesLink: View {
    let center: NoticeCenter

    var body: some View {
        NavigationLink {
            NoticesView(center: center)
        } label: {
            HStack {
                Label("Notices", systemImage: "bell")
                Spacer()
                if center.unreadCount > 0 {
                    Text("\(center.unreadCount)")
                        .font(.subheadline.weight(.semibold))
                        .padding(.horizontal, 8)
                        .background(.red, in: .capsule)
                        .foregroundStyle(.white)
                        .accessibilityLabel("\(center.unreadCount) new")
                }
            }
        }
        .task { await center.load() }
    }
}
