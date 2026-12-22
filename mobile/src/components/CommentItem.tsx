import { StyleSheet, Text, View } from "react-native";
import { useTranslation } from "react-i18next";

import { colors, spacing, typography } from "../constants/theme";
import type { Comment } from "../types/social";
import { useFormat } from "../i18n/useFormat";
import { authorDisplayName } from "../utils/authors";
import { Avatar } from "./Avatar";

export function CommentItem({ comment }: { comment: Comment }) {
    const { t } = useTranslation();
    const { timeAgo } = useFormat();
    const authorName = authorDisplayName(comment.author, t("common.deletedUser"));

    return (
        <View style={styles.row}>
            <Avatar
                name={authorName}
                imageUrl={comment.author.profileImageUrl}
                size={36}
            />
            <View style={styles.body}>
                <View style={styles.header}>
                    <Text style={styles.author} numberOfLines={1}>
                        {authorName}
                    </Text>
                    <Text style={styles.time}>{timeAgo(comment.createdAt)}</Text>
                </View>
                <Text style={styles.text}>{comment.text}</Text>
            </View>
        </View>
    );
}

const styles = StyleSheet.create({
    row: {
        flexDirection: "row",
        gap: spacing.md,
        paddingVertical: spacing.md,
    },
    body: {
        flex: 1,
    },
    header: {
        flexDirection: "row",
        alignItems: "baseline",
        gap: spacing.sm,
        marginBottom: 2,
    },
    author: {
        ...typography.label,
        color: colors.text,
        flexShrink: 1,
    },
    time: {
        ...typography.caption,
        color: colors.secondaryText,
    },
    text: {
        ...typography.body,
        color: colors.text,
    },
});
