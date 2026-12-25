<template>
  <h1 class="mt-4 mb-2">Admin</h1>
  <nav aria-label="Admin" class="d-flex flex-wrap ga-2 mb-6">
    <v-btn to="/admin" exact variant="text">Overview</v-btn>
    <v-btn to="/admin/restaurants" variant="text">Restaurants</v-btn>
    <v-btn to="/admin/users" variant="text">Staff</v-btn>
  </nav>
  <router-view />
</template>
