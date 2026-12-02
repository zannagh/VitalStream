import SwiftUI
import VitalStreamKit

/// The server's notices, read only: what happened, when, and what it concerns. There are no health values in them.
/// Marking a notice read happens on the server's web page.
struct NoticesView: View {
    let center: NoticeCenter

    var body: some View {
        List {
            if let feed = center.feed {
                due("A reset of the account is due", feed.resetDueAt)
                due("Deleting the account is due", feed.deletionDueAt)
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
            } else if center.failed {
                Label("The notices could not be loaded.", systemImage: "wifi.exclamationmark")
            } else {
                ProgressView().frame(maxWidth: .infinity).accessibilityLabel("Loading")
            }
        }
        .privacyCover()
        .navigationTitle("Notices")
        .task { await center.load() }
        .refreshable { await center.load() }
        .onDisappear { center.markShownAsSeen() }
    }

    @ViewBuilder
    private func due(_ title: String, _ date: Date?) -> some View {
        if let date {
            Section {
                Label {
                    Text(title + " " + date.formatted(date: .abbreviated, time: .shortened) + ".")
                } icon: {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                }
            }
        }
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
