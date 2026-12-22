// Sample data used until the app is linked to the backend.
// Shapes mirror the backend DTOs, so replacing this with API calls is mechanical.

import type { OrganizationSummary } from "../types/organizations";
import type { UserSummary } from "../types/posts";
import type { AppNotification, Comment } from "../types/social";
import type { AppPostDetails } from "../types/ui";

const photo = (id: string) =>
    `https://images.unsplash.com/${id}?w=900&auto=format&fit=crop`;

function ago(days: number, hour = 12, minute = 0): string {
    const date = new Date();
    date.setDate(date.getDate() - days);
    date.setHours(hour, minute, 0, 0);
    return date.toISOString();
}

function minutesAgo(minutes: number): string {
    return new Date(Date.now() - minutes * 60_000).toISOString();
}

export const DEMO_USER_ID = "u-me";

export const demoUser = {
    id: DEMO_USER_ID,
    entraId: null,
    displayName: "Alex Popescu",
    email: "alex.popescu@example.com",
    profileImageUrl: null,
} as const;

const users: Record<string, UserSummary> = {
    me: { id: DEMO_USER_ID, displayName: "Alex Popescu", profileImageUrl: null, isDeleted: false },
    andrei: { id: "u-andrei", displayName: "Andrei M.", profileImageUrl: null, isDeleted: false },
    maria: { id: "u-maria", displayName: "Maria P.", profileImageUrl: null, isDeleted: false },
    elena: { id: "u-elena", displayName: "Elena D.", profileImageUrl: null, isDeleted: false },
    radu: { id: "u-radu", displayName: "Radu T.", profileImageUrl: null, isDeleted: false },
    ioana: { id: "u-ioana", displayName: "Ioana S.", profileImageUrl: null, isDeleted: false },
    vlad: { id: "u-vlad", displayName: "Vlad C.", profileImageUrl: null, isDeleted: false },
};

type Seed = Omit<
    AppPostDetails,
    | "shortDescription"
    | "mainImageUrl"
    | "isSaved"
    | "isOwner"
    | "commentCount"
    | "updatedAt"
    | "images"
> & { imageUrls: string[] };

const seeds: Seed[] = [
    {
        id: "p-max",
        type: "Lost",
        status: "Active",
        animalName: "Max",
        species: "Dog",
        breed: "Golden Retriever",
        color: "Golden",
        identifyingDetails: "Blue collar with a silver tag. Small scar above the left eye.",
        description:
            "Max slipped out of the yard last night while the gate was open. He is very friendly, answers to his name and loves treats. He may be hungry and scared. Please do not chase him — call out softly and let him come to you.",
        locationDescription: "Timișoara, Student Campus area",
        latitude: 45.7472,
        longitude: 21.2253,
        isLocationApproximate: false,
        incidentAt: ago(1, 21, 30),
        author: users.andrei,
        createdAt: ago(1, 22, 10),
        resolvedAt: null,
        imageUrls: [photo("photo-1552053831-71594a27632d")],
    },
    {
        id: "p-tabby-found",
        type: "Found",
        status: "Active",
        animalName: null,
        species: "Cat",
        breed: "European Shorthair",
        color: "Brown tabby",
        identifyingDetails: "Green eyes, no collar. Seems well fed and used to people.",
        description:
            "Found this tabby sitting calmly next to the park entrance. She let me pet her right away so she is probably someone's pet. I'm keeping her indoors tonight and can bring her to a vet to check for a microchip.",
        locationDescription: "Timișoara, Iosefin district",
        latitude: 45.7453,
        longitude: 21.2,
        isLocationApproximate: true,
        incidentAt: ago(0, 9, 15),
        author: users.maria,
        createdAt: ago(0, 10, 5),
        resolvedAt: null,
        imageUrls: [photo("photo-1518791841217-8f162f1e1131"), photo("photo-1495360010541-f48722b34f7d")],
    },
    {
        id: "p-luna",
        type: "Lost",
        status: "Active",
        animalName: "Luna",
        species: "Cat",
        breed: "European Shorthair",
        color: "Black and white",
        identifyingDetails: "White paws and chest, black patch over one eye. Wears a red collar.",
        description:
            "Luna is shy and will probably hide under cars or in basements. She is indoor-only and escaped through a window. If you see her, please send a comment — gentle approach and a can of tuna works best.",
        locationDescription: "Timișoara, Lipovei area",
        latitude: 45.766,
        longitude: 21.202,
        isLocationApproximate: false,
        incidentAt: ago(2, 18, 0),
        author: users.elena,
        createdAt: ago(2, 19, 20),
        resolvedAt: null,
        imageUrls: [photo("photo-1514888286974-6c03e2ca1dba")],
    },
    {
        id: "p-found-jack",
        type: "Found",
        status: "Active",
        animalName: null,
        species: "Dog",
        breed: "Jack Russell mix",
        color: "White, black and tan",
        identifyingDetails: "No collar. Energetic, friendly, about 2 years old.",
        description:
            "This little guy was running in circles near the Fabric tram stop. Very friendly with people and other dogs. He is safe with me for now.",
        locationDescription: "Timișoara, Fabric district",
        latitude: 45.76,
        longitude: 21.24,
        isLocationApproximate: false,
        incidentAt: ago(1, 8, 45),
        author: users.ioana,
        createdAt: ago(1, 9, 30),
        resolvedAt: null,
        imageUrls: [photo("photo-1561037404-61cd46aa615b")],
    },
    {
        id: "p-rocky",
        type: "Lost",
        status: "Active",
        animalName: "Rocky",
        species: "Dog",
        breed: "Beagle",
        color: "Tricolour",
        identifyingDetails: "Black collar, microchipped. Answers to Rocky.",
        description:
            "Rocky followed a scent and got separated from us during our evening walk. He is microchipped and very food motivated.",
        locationDescription: "Cluj-Napoca, Mănăștur",
        latitude: 46.7518,
        longitude: 23.556,
        isLocationApproximate: false,
        incidentAt: ago(3, 19, 30),
        author: users.radu,
        createdAt: ago(3, 20, 15),
        resolvedAt: null,
        imageUrls: [photo("photo-1543466835-00a7907e9de1")],
    },
    {
        id: "p-bruno",
        type: "Lost",
        status: "Active",
        animalName: "Bruno",
        species: "Dog",
        breed: "Pug",
        color: "Black",
        identifyingDetails: "Wears a grey knitted sweater. Flat face, curled tail, a little overweight.",
        description:
            "Bruno got out when the front door was left open. He is a calm, quiet dog and can't run far, so he is probably still somewhere in the neighbourhood. He may have breathing difficulty in the heat, please keep him cool if you find him.",
        locationDescription: "București, Drumul Taberei",
        latitude: 44.42,
        longitude: 26.03,
        isLocationApproximate: false,
        incidentAt: ago(2, 16, 40),
        author: users.me,
        createdAt: ago(2, 17, 5),
        resolvedAt: null,
        imageUrls: [photo("photo-1517849845537-4d257902454a")],
    },
    {
        id: "p-found-frenchie",
        type: "Found",
        status: "Active",
        animalName: null,
        species: "Dog",
        breed: "French Bulldog",
        color: "Fawn",
        identifyingDetails: "Yellow sweater, no tag. Snores loudly.",
        description:
            "Found wandering near the Titan park entrance this morning. Very sleepy and friendly. I have him at home and can meet near the park.",
        locationDescription: "București, Titan",
        latitude: 44.4235,
        longitude: 26.1675,
        isLocationApproximate: true,
        incidentAt: ago(0, 7, 50),
        author: users.vlad,
        createdAt: minutesAgo(95),
        resolvedAt: null,
        imageUrls: [photo("photo-1583511655857-d19b40a7a54e")],
    },
    {
        id: "p-found-orange",
        type: "Found",
        status: "Active",
        animalName: null,
        species: "Cat",
        breed: null,
        color: "Orange",
        identifyingDetails: "Long fur, very vocal. Looks healthy.",
        description:
            "Orange cat found meowing on a staircase in a block of flats. Fed and sheltered for now. Looking for the owner.",
        locationDescription: "Iași, Copou",
        latitude: 47.185,
        longitude: 27.568,
        isLocationApproximate: false,
        incidentAt: ago(4, 14, 0),
        author: users.vlad,
        createdAt: ago(4, 15, 10),
        resolvedAt: null,
        imageUrls: [photo("photo-1573865526739-10659fec78a5")],
    },
    {
        id: "p-miso",
        type: "Lost",
        status: "Active",
        animalName: "Miso",
        species: "Cat",
        breed: "Domestic Shorthair",
        color: "White, grey and orange",
        identifyingDetails: "Yellow bandana, smiles a lot. Neutered male.",
        description:
            "Miso has been missing since Sunday. He usually stays near the house but has not been back in two days.",
        locationDescription: "Brașov, Old Town",
        latitude: 45.6427,
        longitude: 25.5887,
        isLocationApproximate: false,
        incidentAt: ago(5, 10, 0),
        author: users.me,
        createdAt: ago(5, 11, 20),
        resolvedAt: null,
        imageUrls: [photo("photo-1543852786-1cf6624b9987")],
    },
    {
        id: "p-coco",
        type: "Lost",
        status: "Active",
        animalName: "Coco",
        species: "Dog",
        breed: "Pembroke Welsh Corgi",
        color: "Tan and white",
        identifyingDetails: "Puppy, around 5 months. Big ears, no collar yet.",
        description:
            "Coco ran off the beach path while we were on holiday. She is still very young and not used to the area.",
        locationDescription: "Constanța, Mamaia",
        latitude: 44.2552,
        longitude: 28.6205,
        isLocationApproximate: false,
        incidentAt: ago(6, 17, 15),
        author: users.maria,
        createdAt: ago(6, 18, 0),
        resolvedAt: null,
        imageUrls: [photo("photo-1537151625747-768eb6cf92b2")],
    },
    {
        id: "p-hamster",
        type: "Found",
        status: "Active",
        animalName: null,
        species: "Other",
        breed: "Syrian hamster",
        color: "Golden",
        identifyingDetails: "Very tame, likely escaped from a home.",
        description:
            "A hamster was sitting on our building's entrance mat. It is warm and safe in a box with water and some seeds.",
        locationDescription: "Oradea, Rogerius",
        latitude: 47.0465,
        longitude: 21.9189,
        isLocationApproximate: true,
        incidentAt: ago(2, 20, 30),
        author: users.ioana,
        createdAt: ago(2, 21, 0),
        resolvedAt: null,
        imageUrls: [photo("photo-1425082661705-1834bfd09dca")],
    },
    {
        id: "p-daisy",
        type: "Lost",
        status: "Resolved",
        animalName: "Daisy",
        species: "Dog",
        breed: "Border Collie mix",
        color: "White and brown",
        identifyingDetails: "Pink collar, very energetic.",
        description:
            "Daisy was lost near Calea Aradului. Thanks to everyone who shared — she is back home safe!",
        locationDescription: "Timișoara, Calea Aradului",
        latitude: 45.7739,
        longitude: 21.1971,
        isLocationApproximate: false,
        incidentAt: ago(14, 15, 0),
        author: users.me,
        createdAt: ago(14, 16, 0),
        resolvedAt: ago(12, 11, 0),
        imageUrls: [photo("photo-1587300003388-59208cc962cb")],
    },
];

function toPost(seed: Seed): AppPostDetails {
    const { imageUrls, ...rest } = seed;
    const description = seed.description ?? "";

    return {
        ...rest,
        shortDescription:
            description.length > 140
                ? `${description.slice(0, 137).trimEnd()}…`
                : description,
        mainImageUrl: imageUrls[0] ?? null,
        images: imageUrls.map((url, index) => ({
            id: `${seed.id}-img-${index}`,
            url,
            sortOrder: index,
        })),
        updatedAt: seed.createdAt,
        isSaved: ["p-tabby-found", "p-rocky"].includes(seed.id),
        isOwner: seed.author.id === DEMO_USER_ID,
        commentCount: 0,
    };
}

export const initialPosts: AppPostDetails[] = seeds.map(toPost);

export const initialComments: Comment[] = [
    {
        id: "c-1",
        postId: "p-max",
        author: users.maria,
        text: "I think I saw a golden retriever near the Student Campus canteen around 7 AM. He was heading towards the river.",
        createdAt: minutesAgo(60 * 5),
    },
    {
        id: "c-2",
        postId: "p-max",
        author: users.ioana,
        text: "Shared this in two local groups. Fingers crossed!",
        createdAt: minutesAgo(60 * 3),
    },
    {
        id: "c-3",
        postId: "p-max",
        author: users.andrei,
        text: "Thank you both. Heading there now to check around the river.",
        createdAt: minutesAgo(60 * 2),
    },
    {
        id: "c-4",
        postId: "p-bruno",
        author: users.vlad,
        text: "There is a pug-like dog at a vet clinic in Titan. Not sure if it is the same, but worth a call.",
        createdAt: minutesAgo(45),
    },
    {
        id: "c-5",
        postId: "p-bruno",
        author: users.radu,
        text: "Posted a flyer on the Drumul Taberei community board.",
        createdAt: minutesAgo(25),
    },
];

export const initialNotifications: AppNotification[] = [
    {
        id: "n-1",
        type: "PossibleMatch",
        title: "",
        message: "",
        content: {
            titleKey: "notifications.mock.possibleMatchTitle",
            messageKey: "notifications.mock.foundSmallDog",
            params: { name: "Bruno", place: "București, Titan" },
        },
        postId: "p-found-frenchie",
        isRead: false,
        createdAt: minutesAgo(90),
    },
    {
        id: "n-2",
        type: "Activity",
        title: "",
        message: "",
        content: {
            titleKey: "notifications.mock.newCommentTitle",
            messageKey: "notifications.mock.newCommentMessage",
            // The quoted excerpt is user-written content, so it is intentionally not translated.
            params: {
                name: "Bruno",
                author: "Vlad C.",
                excerpt: "There is a pug-like dog at a vet clinic in Titan…",
            },
        },
        postId: "p-bruno",
        isRead: false,
        createdAt: minutesAgo(45),
    },
    {
        id: "n-3",
        type: "PossibleMatch",
        title: "",
        message: "",
        content: {
            titleKey: "notifications.mock.possibleMatchTitle",
            messageKey: "notifications.mock.foundOrangeCat",
            params: { name: "Miso", place: "Iași" },
        },
        postId: "p-found-orange",
        isRead: true,
        createdAt: ago(3, 16, 30),
    },
    {
        id: "n-4",
        type: "ReportUpdate",
        title: "",
        message: "",
        content: {
            titleKey: "notifications.mock.resolvedTitle",
            messageKey: "notifications.mock.resolvedMessage",
            params: { name: "Daisy" },
        },
        postId: "p-daisy",
        isRead: true,
        createdAt: ago(12, 11, 0),
    },
];

export const organizations: OrganizationSummary[] = [
    {
        id: "o-paws-hearts",
        name: "Paws & Hearts Shelter",
        type: "NGO",
        address: "Str. Libertății 24, Timișoara",
        latitude: 45.733,
        longitude: 21.24,
        phone: "+40 700 000 101",
        website: "https://example.org/paws-hearts",
        openingHours: "Mon–Sat 10:00–17:00",
        distanceKm: null,
    },
    {
        id: "o-second-chance",
        name: "Second Chance Animal Rescue",
        type: "NGO",
        address: "Str. Fabricii 8, Cluj-Napoca",
        latitude: 46.76,
        longitude: 23.58,
        phone: "+40 700 000 102",
        website: null,
        openingHours: "Daily 09:00–16:00",
        distanceKm: null,
    },
    {
        id: "o-bucharest-strays",
        name: "București Strays Alliance",
        type: "NGO",
        address: "Șos. Olteniței 112, București",
        latitude: 44.39,
        longitude: 26.11,
        phone: "+40 700 000 103",
        website: "https://example.org/strays-alliance",
        openingHours: "Mon–Fri 09:00–18:00",
        distanceKm: null,
    },
    {
        id: "o-iasi-aid",
        name: "Iași Animal Aid",
        type: "NGO",
        address: "Str. Păcurari 45, Iași",
        latitude: 47.15,
        longitude: 27.6,
        phone: "+40 700 000 104",
        website: null,
        openingHours: null,
        distanceKm: null,
    },
    {
        id: "o-brasov-rescue",
        name: "Brașov Pet Rescue",
        type: "NGO",
        address: "Str. Lungă 130, Brașov",
        latitude: 45.66,
        longitude: 25.61,
        phone: "+40 700 000 105",
        website: null,
        openingHours: "Tue–Sun 10:00–16:00",
        distanceKm: null,
    },
    {
        id: "o-timis-vet",
        name: "Timiș Vet Care",
        type: "VeterinaryClinic",
        address: "Bd. Take Ionescu 31, Timișoara",
        latitude: 45.755,
        longitude: 21.23,
        phone: "+40 700 000 201",
        website: "https://example.org/timis-vet",
        openingHours: "Mon–Fri 08:00–20:00, Sat 09:00–14:00",
        distanceKm: null,
    },
    {
        id: "o-cluj-vet",
        name: "CityPaws Veterinary Clinic",
        type: "VeterinaryClinic",
        address: "Str. Memorandumului 15, Cluj-Napoca",
        latitude: 46.77,
        longitude: 23.6,
        phone: "+40 700 000 202",
        website: null,
        openingHours: "Mon–Sat 09:00–19:00",
        distanceKm: null,
    },
    {
        id: "o-urgent-vet",
        name: "Vet Urgent 24/7",
        type: "VeterinaryClinic",
        address: "Calea Victoriei 201, București",
        latitude: 44.44,
        longitude: 26.1,
        phone: "+40 700 000 203",
        website: "https://example.org/vet-urgent",
        openingHours: "Open 24/7",
        distanceKm: null,
    },
    {
        id: "o-brasov-vet",
        name: "Carpathian Animal Hospital",
        type: "VeterinaryClinic",
        address: "Str. Castelului 5, Brașov",
        latitude: 45.65,
        longitude: 25.6,
        phone: "+40 700 000 204",
        website: null,
        openingHours: "Mon–Fri 08:00–18:00",
        distanceKm: null,
    },
    {
        id: "o-iasi-vet",
        name: "Iași Pet Clinic",
        type: "VeterinaryClinic",
        address: "Bd. Carol I 22, Iași",
        latitude: 47.17,
        longitude: 27.58,
        phone: "+40 700 000 205",
        website: null,
        openingHours: "Mon–Sat 09:00–18:00",
        distanceKm: null,
    },
    {
        id: "o-constanta-vet",
        name: "Constanța Seaside Vet",
        type: "VeterinaryClinic",
        address: "Bd. Mamaia 70, Constanța",
        latitude: 44.18,
        longitude: 28.64,
        phone: "+40 700 000 206",
        website: null,
        openingHours: "Daily 09:00–21:00",
        distanceKm: null,
    },
    {
        id: "o-oradea-vet",
        name: "Oradea Vet Center",
        type: "VeterinaryClinic",
        address: "Str. Republicii 9, Oradea",
        latitude: 47.06,
        longitude: 21.93,
        phone: "+40 700 000 207",
        website: null,
        openingHours: "Mon–Fri 09:00–17:00",
        distanceKm: null,
    },
];
