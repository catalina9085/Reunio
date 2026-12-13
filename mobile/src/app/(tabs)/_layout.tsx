import { StyleSheet, View } from "react-native";
import { Ionicons } from "@expo/vector-icons";
import { Tabs } from "expo-router";
import { useTranslation } from "react-i18next";
import { useSafeAreaInsets } from "react-native-safe-area-context";

import { colors, shadows } from "../../constants/theme";
import { useNotifications } from "../../context/NotificationsContext";

type IconName = keyof typeof Ionicons.glyphMap;

const TABS: Record<
    string,
    { titleKey: string; icon: IconName; focusedIcon: IconName }
> = {
    index: { titleKey: "tabs.home", icon: "home-outline", focusedIcon: "home" },
    map: { titleKey: "tabs.map", icon: "map-outline", focusedIcon: "map" },
    publish: { titleKey: "tabs.publish", icon: "add", focusedIcon: "add" },
    notifications: {
        titleKey: "tabs.notifications",
        icon: "notifications-outline",
        focusedIcon: "notifications",
    },
    account: { titleKey: "tabs.account", icon: "person-outline", focusedIcon: "person" },
};

export default function TabsLayout() {
    const { t } = useTranslation();
    const insets = useSafeAreaInsets();
    const { unreadCount } = useNotifications();

    return (
        <Tabs
            screenOptions={({ route }) => {
                const tab = TABS[route.name];
                const isPublish = route.name === "publish";

                return {
                    headerShown: false,
                    title: t(tab.titleKey),
                    tabBarActiveTintColor: colors.primary,
                    tabBarInactiveTintColor: colors.secondaryText,
                    tabBarLabelStyle: { fontSize: 11, fontWeight: "600" },
                    tabBarStyle: {
                        height: 62 + insets.bottom,
                        paddingTop: 8,
                        paddingBottom: Math.max(insets.bottom, 8),
                        backgroundColor: colors.surface,
                        borderTopColor: colors.border,
                    },
                    tabBarIcon: ({ size, focused }) =>
                        isPublish ? (
                            <View style={styles.publishButton}>
                                <Ionicons name="add" size={30} color={colors.white} />
                            </View>
                        ) : (
                            <Ionicons
                                name={focused ? tab.focusedIcon : tab.icon}
                                size={size}
                                color={focused ? colors.primary : colors.secondaryText}
                            />
                        ),
                };
            }}
        >
            <Tabs.Screen name="index" />
            <Tabs.Screen name="map" />
            <Tabs.Screen name="publish" />
            <Tabs.Screen
                name="notifications"
                options={{ tabBarBadge: unreadCount > 0 ? unreadCount : undefined }}
            />
            <Tabs.Screen name="account" />
        </Tabs>
    );
}

const styles = StyleSheet.create({
    publishButton: {
        width: 52,
        height: 52,
        marginTop: -18,
        borderRadius: 26,
        alignItems: "center",
        justifyContent: "center",
        backgroundColor: colors.primary,
        borderWidth: 4,
        borderColor: colors.surface,
        ...shadows.raised,
    },
});
