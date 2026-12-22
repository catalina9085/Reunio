import { useState } from "react";
import { Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { router, type Href } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { Avatar } from "../../components/Avatar";
import { Button } from "../../components/Button";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { colors, radius, spacing, typography } from "../../constants/theme";
import { useAuth } from "../../context/AuthContext";

const MENU: { icon: keyof typeof Ionicons.glyphMap; labelKey: string; href: Href }[] = [
    { icon: "albums-outline", labelKey: "account.myReports", href: "/profile/my-reports" },
    { icon: "bookmark-outline", labelKey: "account.saved", href: "/profile/saved" },
    { icon: "settings-outline", labelKey: "account.settings", href: "/profile/settings" },
    {
        icon: "shield-checkmark-outline",
        labelKey: "account.privacy",
        href: "/profile/privacy",
    },
];

export default function AccountScreen() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { user, signOut } = useAuth();
    const [confirmOpen, setConfirmOpen] = useState(false);

    if (!user) return null;

    return (
        <ScrollView
            style={styles.screen}
            contentContainerStyle={[
                styles.content,
                { paddingTop: insets.top + spacing.xl },
            ]}
            showsVerticalScrollIndicator={false}
        >
            <Text style={styles.heading}>{t("tabs.account")}</Text>

            <View style={styles.profile}>
                <Avatar name={user.displayName} imageUrl={user.profileImageUrl} size={84} />
                <Text style={styles.name}>{user.displayName}</Text>
                {user.email ? <Text style={styles.email}>{user.email}</Text> : null}
                <Button
                    title={t("account.editProfile")}
                    variant="secondary"
                    icon="create-outline"
                    onPress={() => router.push("/profile/edit")}
                    style={styles.editButton}
                />
            </View>

            <View style={styles.menu}>
                {MENU.map((item, index) => (
                    <Pressable
                        key={item.labelKey}
                        onPress={() => router.push(item.href)}
                        accessibilityRole="button"
                        style={({ pressed }) => [
                            styles.menuItem,
                            index < MENU.length - 1 && styles.menuItemBorder,
                            pressed && { backgroundColor: colors.background },
                        ]}
                    >
                        <View style={styles.menuIcon}>
                            <Ionicons name={item.icon} size={20} color={colors.primary} />
                        </View>
                        <Text style={styles.menuText}>{t(item.labelKey)}</Text>
                        <Ionicons
                            name="chevron-forward"
                            size={20}
                            color={colors.secondaryText}
                        />
                    </Pressable>
                ))}
            </View>

            <Button
                title={t("account.logout")}
                variant="danger"
                icon="log-out-outline"
                onPress={() => setConfirmOpen(true)}
                style={styles.logout}
            />

            <ConfirmDialog
                visible={confirmOpen}
                title={t("account.logoutTitle")}
                message={t("account.logoutMessage")}
                confirmLabel={t("account.logout")}
                destructive
                onCancel={() => setConfirmOpen(false)}
                onConfirm={async () => {
                    setConfirmOpen(false);
                    await signOut();
                }}
            />
        </ScrollView>
    );
}

const styles = StyleSheet.create({
    screen: {
        flex: 1,
        backgroundColor: colors.background,
    },
    content: {
        paddingHorizontal: spacing.lg,
        paddingBottom: spacing.xxl,
    },
    heading: {
        ...typography.largeTitle,
        color: colors.text,
    },
    profile: {
        alignItems: "center",
        paddingVertical: spacing.xl,
        gap: spacing.xs,
    },
    name: {
        ...typography.title,
        color: colors.text,
        marginTop: spacing.md,
    },
    email: {
        ...typography.body,
        color: colors.secondaryText,
    },
    editButton: {
        marginTop: spacing.md,
        minHeight: 44,
    },
    menu: {
        backgroundColor: colors.surface,
        borderRadius: radius.lg,
        borderWidth: 1,
        borderColor: colors.border,
        overflow: "hidden",
    },
    menuItem: {
        flexDirection: "row",
        alignItems: "center",
        gap: spacing.md,
        paddingHorizontal: spacing.lg,
        paddingVertical: spacing.lg,
    },
    menuItemBorder: {
        borderBottomWidth: 1,
        borderBottomColor: colors.border,
    },
    menuIcon: {
        width: 36,
        height: 36,
        borderRadius: 18,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primaryLight,
    },
    menuText: {
        ...typography.bodyStrong,
        flex: 1,
        color: colors.text,
    },
    logout: {
        marginTop: spacing.xxl,
    },
});
